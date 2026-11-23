// StrayRat WebGL 传输桥 —— 浏览器 WebSocket 的 C# 门面
//
// 注意作用域：Unity 构建 jslib 时会把 mergeInto 里的函数体序列化成字符串再拼接，
// 文件顶层的 var 声明不会跟着进去（会报 "__srwsNextSlot is not defined"）。
// 所以所有状态一律挂在 Module 上，Module 在 WebGL 运行时是始终存在的。

mergeInto(LibraryManager.library, {

  // 分配一块固定大小的接收缓冲。C# 在 Awake 时调一次，之后复用。
  SRWS_AllocBuffer: function (bytes) {
    Module.__srwsBufSize = bytes;
    Module.__srwsBufPtr = _malloc(bytes);
    return Module.__srwsBufPtr;
  },

  // 建立连接，返回 slot 句柄。连接是异步的，调用后要轮询 SRWS_Poll。
  SRWS_Connect: function (urlPtr) {
    if (!Module.__srws) {
      Module.__srws = {};
      Module.__srwsNextSlot = 1;
    }

    var url = UTF8ToString(urlPtr);
    var slot = Module.__srwsNextSlot++;
    var entry = { sock: null, state: 0, queue: [], cur: null };
    Module.__srws[slot] = entry;

    var sock;
    try {
      sock = new WebSocket(url);
    } catch (e) {
      entry.state = 3;
      entry.queue.push({ kind: 3, len: 0 });
      return slot;
    }

    sock.binaryType = 'arraybuffer';
    entry.sock = sock;

    sock.onopen = function () {
      entry.state = 1;
      entry.queue.push({ kind: 2, len: 0 });
    };

    sock.onclose = function () {
      entry.state = 2;
      entry.queue.push({ kind: 1, len: 0 });
    };

    sock.onerror = function () {
      // onerror 之后浏览器一定还会触发 onclose，这里只标状态，
      // 避免上层收到两次断开。
      if (entry.state !== 1) entry.state = 3;
    };

    sock.onmessage = function (ev) {
      if (typeof ev.data === 'string') return;
      var bytes = new Uint8Array(ev.data);
      var need = bytes.length;
      // 游戏协议包最大不过几百字节。超过缓冲说明这一帧已经不可信，直接丢。
      if (need === 0 || need > (Module.__srwsBufSize || 0)) return;
      var copy = new Uint8Array(need);
      copy.set(bytes);
      entry.queue.push({ kind: 0, data: copy, len: need });
    };

    return slot;
  },

  // 0=连接中 1=已连接 2=已关闭 3=出错
  SRWS_State: function (slot) {
    var e = Module.__srws && Module.__srws[slot];
    return e ? e.state : 2;
  },

  SRWS_Send: function (slot, ptr, len) {
    var e = Module.__srws && Module.__srws[slot];
    if (!e || e.state !== 1 || !e.sock) return 0;
    try {
      var view = new Uint8Array(HEAPU8.buffer, ptr, len);
      // slice 一份再发，防止调用方随后复用同一块托管缓冲。
      e.sock.send(view.slice());
      return 1;
    } catch (err) {
      return 0;
    }
  },

  // 0=数据 1=关闭 2=已连接 3=错误 -1=队列空
  // kind=0 时数据已写进缓冲区，用 SRWS_CurrentLength 取长度。
  SRWS_Poll: function (slot) {
    var e = Module.__srws && Module.__srws[slot];
    if (!e || e.queue.length === 0) return -1;
    var item = e.queue.shift();
    e.cur = item;
    if (item.kind === 0) {
      HEAPU8.set(item.data, Module.__srwsBufPtr);
      return 0;
    }
    return item.kind;
  },

  SRWS_CurrentLength: function (slot) {
    var e = Module.__srws && Module.__srws[slot];
    return e && e.cur ? e.cur.len : 0;
  },

  SRWS_BufferPointer: function () {
    return Module.__srwsBufPtr || 0;
  },

  SRWS_Close: function (slot) {
    var e = Module.__srws && Module.__srws[slot];
    if (!e) return;
    try {
      if (e.sock) e.sock.close();
    } catch (err) {}
    e.queue.length = 0;
    e.state = 2;
    delete Module.__srws[slot];
  },
});
