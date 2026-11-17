#if UNITY_WEBGL && !UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Unity.Netcode;
using UnityEngine;

namespace StrayRat.Web
{
    /// <summary>
    /// WebGL 专用传输层。
    ///
    /// 浏览器既不能监听端口，也不能发 UDP，原生的 UnityTransport 在网页里是废的：
    /// UTP 1.5 在 UNITY_WEBGL 下会把 NetworkDriver 换成 IPCNetworkInterface，
    /// 源码里直接写着 "not currently supported in WebGL"。
    ///
    /// 这里改成：所有浏览器都通过 WebSocket 连一台中继，中继只做字节转发，
    /// 由房主的浏览器承担 NGO 服务器角色。
    ///
    /// 房主本地玩家的消息由 NGO 自己内部投递，不走 transport（NGO 1.15.1 的
    /// UnityTransport.Send 在 clientId == ServerClientId 时直接返回），
    /// 所以这里只需要处理远程玩家。
    /// </summary>
    public sealed class SRWebSocketTransport : NetworkTransport
    {
        private const int BufferSize = 64 * 1024;
        private const int PoolSize = 4;

        // 以下常量必须与 relay/server.js 逐个对应
        private const byte F_TO_HOST = 0x02;       // 加入者 -> 房主
        private const byte F_CLIENT_DATA = 0x01;   // 房主收到的某加入者数据 / 房主发给某加入者
        private const byte F_HOST_DATA = 0x02;     // 加入者收到的房主数据
        private const byte F_ASSIGN = 0x03;        // 分配 id（附带房主是否就绪）
        private const byte F_PEER_JOIN = 0x04;     // 有人加入
        private const byte F_PEER_LEAVE = 0x05;    // 有人离开
        private const byte F_ERROR = 0x06;         // 加入者侧错误
        private const byte F_HOST_REJECT = 0x07;   // 房主侧错误
        private const byte F_HOST_READY = 0x08;    // 房主已就绪

        [DllImport("__Internal")] private static extern int SRWS_AllocBuffer(int bytes);
        [DllImport("__Internal")] private static extern int SRWS_Connect(string url);
        [DllImport("__Internal")] private static extern int SRWS_State(int slot);
        [DllImport("__Internal")] private static extern int SRWS_Send(int slot, IntPtr ptr, int len);
        [DllImport("__Internal")] private static extern int SRWS_Poll(int slot);
        [DllImport("__Internal")] private static extern int SRWS_CurrentLength(int slot);
        [DllImport("__Internal")] private static extern void SRWS_Close(int slot);

        [Tooltip("中继服务器地址，例如 wss://relay.example.com/ws")]
        public string RelayUrl = "";

        [Tooltip("房间号，同一房间的玩家进同一局")]
        public string Room = "default";

        /// <summary>状态文字回调，给界面显示用。</summary>
        public event Action<string> OnStatus;

        public bool HostMode { get; private set; }
        public bool Connected { get; private set; }
        public ulong LocalPeerId => _myId;

        private int _slot = -1;
        private IntPtr _recvPtr;
        private IntPtr _sendPtr;

        private readonly byte[] _recv = new byte[BufferSize];
        private readonly byte[][] _pool = new byte[PoolSize][];
        private int _poolIndex;

        private readonly Queue<NetEvent> _events = new Queue<NetEvent>();
        // WebSocket 还没握手完成时 NGO 就会发 ConnectionRequest。
        // 那是唯一一次机会，丢了就只能等 10 秒超时，所以必须先存下来。
        private readonly Queue<byte[]> _pendingData = new Queue<byte[]>();
        private readonly Queue<ulong> _pendingTo = new Queue<ulong>();
        private readonly HashSet<ulong> _peers = new HashSet<ulong>();

        private bool _running;
        private bool _announcedConnected;
        private ulong _myId;

        private struct NetEvent
        {
            public NetworkEvent Type;
            public ulong ClientId;
            public byte[] Payload;
            public int Length;
        }

        // NGO 约定：0 表示“服务器”
        public override ulong ServerClientId => 0;

        public override void Initialize(NetworkManager networkManager = null)
        {
            if (_recvPtr == IntPtr.Zero)
            {
                _recvPtr = (IntPtr)SRWS_AllocBuffer(BufferSize);
            }
            if (_sendPtr == IntPtr.Zero)
            {
                _sendPtr = Marshal.AllocHGlobal(BufferSize);
            }
            if (_pool[0] == null)
            {
                for (int i = 0; i < PoolSize; i++)
                {
                    _pool[i] = new byte[BufferSize];
                }
            }
        }

        public override bool StartServer()
        {
            HostMode = true;
            return Begin();
        }

        public override bool StartClient()
        {
            HostMode = false;
            return Begin();
        }

        private bool Begin()
        {
            if (_running) return false;
            if (string.IsNullOrEmpty(RelayUrl))
            {
                Debug.LogError("[SRWS] 中继地址为空，无法启动网络");
                OnStatus?.Invoke("中继地址为空");
                return false;
            }

            Initialize(null);

            string sep = RelayUrl.Contains("?") ? "&" : "?";
            string url = RelayUrl + sep
                + "room=" + Uri.EscapeDataString(string.IsNullOrEmpty(Room) ? "default" : Room)
                + "&role=" + (HostMode ? "host" : "client");

            _slot = SRWS_Connect(url);
            _running = true;
            // 逻辑上立刻允许发送：真正的字节会先进待发队列，
            // 等 WebSocket 握手完成再补发。
            Connected = true;
            _announcedConnected = false;
            _events.Clear();
            _peers.Clear();
            _pendingData.Clear();
            _pendingTo.Clear();

            Debug.Log($"[SRWS] 正在连接 {url}");
            OnStatus?.Invoke("连接中继…");
            return true;
        }

        private void Update()
        {
            if (!_running) return;
            Drain();
        }

        private void Drain()
        {
            // 一帧最多处理 256 个事件，异常时也不至于卡死主线程
            for (int guard = 0; guard < 256; guard++)
            {
                int kind = SRWS_Poll(_slot);
                if (kind < 0) break;

                if (kind == 2)
                {
                    Debug.Log("[SRWS] WebSocket 已建立");
                    // 通道一建立就要允许发送。房主不会收到中继的"分配 id"帧
                    // （中继只给加入者发），如果只在那里置位，房主的
                    // ConnectionApproved 会被 Send 的守卫全部丢掉，
                    // 加入者就会在 NGO 的 10 秒握手超时后断开。
                    Connected = true;
                    FlushPending();
                    OnStatus?.Invoke(HostMode ? "已连中继，等待玩家" : "已连中继，等待房主");
                }
                else if (kind == 1 || kind == 3)
                {
                    FailLocally("与中继断开");
                }
                else if (kind == 0)
                {
                    HandlePacket();
                }
            }
        }

        private void FailLocally(string reason)
        {
            if (!_running) return;
            _running = false;
            Connected = false;
            _events.Enqueue(new NetEvent { Type = NetworkEvent.Disconnect, ClientId = ServerClientId });
            Debug.LogWarning($"[SRWS] {reason}");
            OnStatus?.Invoke(reason);
        }

        private void HandlePacket()
        {
            int len = SRWS_CurrentLength(_slot);
            if (len <= 0 || len > BufferSize) return;
            Marshal.Copy(_recvPtr, _recv, 0, len);

            byte type = _recv[0];

            // 两个方向的帧共用 0x01/0x02 编号但含义相反，必须按角色分派
            if (HostMode) HandleServerPacket(type, len);
            else HandleClientPacket(type, len);
        }

        /// <summary>房主侧：中继发来的是“某个加入者”的流量与控制帧。</summary>
        private void HandleServerPacket(byte type, int len)
        {
            switch (type)
            {
                case F_CLIENT_DATA:
                    if (len < 6) return;
                    EmitData(BitConverter.ToUInt32(_recv, 1), 5, len - 5);
                    break;

                case F_ASSIGN:
                    if (len >= 5) _myId = BitConverter.ToUInt32(_recv, 1);
                    // 房主不会走 AnnounceConnected（那是加入者的路径），
                    // 但中继一旦分配了 id 就说明通道可用，必须立刻放行 Send，
                    // 否则房主发不出 ConnectionApproved，加入者会在 10 秒后超时。
                    Connected = true;
                    Debug.Log($"[SRWS] 房主已就绪 id={_myId}");
                    break;

                case F_PEER_JOIN:
                    if (len < 5) return;
                    HandlePeerJoined(BitConverter.ToUInt32(_recv, 1));
                    break;

                case F_PEER_LEAVE:
                    if (len < 5) return;
                    HandlePeerLeft(BitConverter.ToUInt32(_recv, 1));
                    break;

                case F_HOST_REJECT:
                    FailLocally("该房间已经有房主了");
                    break;

                default:
                    Debug.LogWarning($"[SRWS] 房主收到未知帧 0x{type:X2} 长度={len}");
                    break;
            }
        }

        /// <summary>加入者侧：中继发来的是房主的流量与控制帧。</summary>
        private void HandleClientPacket(byte type, int len)
        {
            switch (type)
            {
                case F_ASSIGN:
                    if (len < 6) return;
                    _myId = BitConverter.ToUInt32(_recv, 1);
                    Debug.Log($"[SRWS] 分配 id={_myId} 房主在场={_recv[5] != 0}");
                    if (_recv[5] != 0) AnnounceConnected();
                    break;

                case F_HOST_READY:
                    AnnounceConnected();
                    break;

                case F_HOST_DATA:
                    if (len < 2) return;
                    EmitData(ServerClientId, 1, len - 1);
                    break;

                case F_ERROR:
                    FailLocally(len > 5 && _recv[5] == 2 ? "房主已离开" : "房间已满");
                    break;

                default:
                    Debug.LogWarning($"[SRWS] 加入者收到未知帧 0x{type:X2} 长度={len}");
                    break;
            }
        }

        private void HandlePeerJoined(ulong clientId)
        {
            if (!_peers.Add(clientId)) return;
            Debug.Log($"[SRWS] 玩家加入 id={clientId}");
            _events.Enqueue(new NetEvent { Type = NetworkEvent.Connect, ClientId = clientId });
            OnStatus?.Invoke($"玩家加入（共 {_peers.Count + 1} 人）");
        }

        private void HandlePeerLeft(ulong clientId)
        {
            if (!_peers.Remove(clientId)) return;
            Debug.Log($"[SRWS] 玩家离开 id={clientId}");
            _events.Enqueue(new NetEvent { Type = NetworkEvent.Disconnect, ClientId = clientId });
        }

        private void AnnounceConnected()
        {
            if (_announcedConnected) return;
            _announcedConnected = true;
            Connected = true;
            _events.Enqueue(new NetEvent { Type = NetworkEvent.Connect, ClientId = ServerClientId });
            Debug.Log("[SRWS] 已连上房主");
            OnStatus?.Invoke("已连上房主");
        }

        private void EmitData(ulong clientId, int offset, int count)
        {
            if (count <= 0) return;

            // NGO 一帧内可能连续取走几十个包，任何有限轮转都会被覆盖。
            // 握手阶段的包一旦被踩就表现为"连接 10 秒后超时"，而且没有任何报错，
            // 所以这里每个包独立分配，优先保证正确性。
            var buf = new byte[count];

            Buffer.BlockCopy(_recv, offset, buf, 0, count);
            _events.Enqueue(new NetEvent
            {
                Type = NetworkEvent.Data,
                ClientId = clientId,
                Payload = buf,
                Length = count,
            });
        }

        public override NetworkEvent PollEvent(out ulong clientId, out ArraySegment<byte> payload, out float receiveTime)
        {
            clientId = ServerClientId;
            payload = default;
            receiveTime = Time.realtimeSinceStartup;

            if (_events.Count == 0)
            {
                // NGO 用 Nothing 终止轮询循环，返回 Data 会造成死循环
                return NetworkEvent.Nothing;
            }

            var ev = _events.Dequeue();
            clientId = ev.ClientId;
            if (ev.Payload != null)
            {
                payload = new ArraySegment<byte>(ev.Payload, 0, ev.Length);
            }
            return ev.Type;
        }

        public override void Send(ulong clientId, ArraySegment<byte> payload, NetworkDelivery networkDelivery)
        {
            if (!_running || payload.Count <= 0 || payload.Array == null) return;

            if (SRWS_State(_slot) != 1)
            {
                // 还没连上，先存着
                if (_pendingData.Count < 1024)
                {
                    var copy = new byte[payload.Count];
                    Buffer.BlockCopy(payload.Array, payload.Offset, copy, 0, payload.Count);
                    _pendingData.Enqueue(copy);
                    _pendingTo.Enqueue(clientId);
                }
                return;
            }

            SendNow(clientId, payload);
        }

        private void FlushPending()
        {
            if (_pendingData.Count == 0) return;
            Debug.Log($"[SRWS] 补发 {_pendingData.Count} 个积压包");
            while (_pendingData.Count > 0)
            {
                var data = _pendingData.Dequeue();
                var to = _pendingTo.Dequeue();
                SendNow(to, new ArraySegment<byte>(data));
            }
        }

        private void SendNow(ulong clientId, ArraySegment<byte> payload)
        {
            if (HostMode)
            {
                SendFrame(F_CLIENT_DATA, (uint)clientId, payload);
            }
            else
            {
                // 加入者只能发给房主，帧头只有 1 字节
                if (1 + payload.Count > BufferSize) return;
                Marshal.WriteByte(_sendPtr, 0, F_TO_HOST);
                Marshal.Copy(payload.Array, payload.Offset, IntPtr.Add(_sendPtr, 1), payload.Count);
                SRWS_Send(_slot, _sendPtr, 1 + payload.Count);
            }
        }

        private void SendFrame(byte type, uint clientId, ArraySegment<byte> payload)
        {
            int total = 5 + payload.Count;
            if (total > BufferSize) return;

            Marshal.WriteByte(_sendPtr, 0, type);
            Marshal.WriteByte(_sendPtr, 1, (byte)(clientId & 0xFF));
            Marshal.WriteByte(_sendPtr, 2, (byte)((clientId >> 8) & 0xFF));
            Marshal.WriteByte(_sendPtr, 3, (byte)((clientId >> 16) & 0xFF));
            Marshal.WriteByte(_sendPtr, 4, (byte)((clientId >> 24) & 0xFF));
            Marshal.Copy(payload.Array, payload.Offset, IntPtr.Add(_sendPtr, 5), payload.Count);

            SRWS_Send(_slot, _sendPtr, total);
        }

        public override void DisconnectRemoteClient(ulong clientId)
        {
            if (_peers.Remove(clientId))
            {
                _events.Enqueue(new NetEvent { Type = NetworkEvent.Disconnect, ClientId = clientId });
            }
        }

        public override void DisconnectLocalClient()
        {
            Shutdown();
        }

        public override ulong GetCurrentRtt(ulong clientId) => 0;

        public override void Shutdown()
        {
            if (_running && _slot >= 0)
            {
                try { SRWS_Close(_slot); } catch (Exception) { }
            }
            _running = false;
            Connected = false;
            _slot = -1;
            _events.Clear();
            _peers.Clear();
            _announcedConnected = false;
        }

        private void OnDestroy()
        {
            Shutdown();
            if (_sendPtr != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(_sendPtr);
                _sendPtr = IntPtr.Zero;
            }
        }
    }
}
#endif
