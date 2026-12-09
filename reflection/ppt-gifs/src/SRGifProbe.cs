using System.Collections;
using System.IO;
using System.Text;
using MPBlocks.Core;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace StrayRat.EditorTools
{
    public static class SRGifProbe
    {
        public static void Run()
        {
            Directory.CreateDirectory("/tmp/gif");
            EditorSceneManager.OpenScene("Assets/Scenes/StrayRat.unity");
            var go = new GameObject("SRGifProbe");
            go.AddComponent<SRGifProbeRunner>();
            EditorApplication.EnterPlaymode();
        }
    }

    public sealed class SRGifProbeRunner : MonoBehaviour
    {
        private IEnumerator Start()
        {
            var sb = new StringBuilder();
            yield return new WaitForSeconds(0.8f);

            SRGame.SinglePlayerRequested = true;
            NetBootstrap boot = FindObjectOfType<NetBootstrap>();
            sb.AppendLine("bootstrap=" + (boot != null));
            if (boot != null) boot.StartServer();

            yield return new WaitForSeconds(8f);

            SRGame g = SRGame.Instance;
            sb.AppendLine("game=" + (g != null));
            if (g != null)
            {
                sb.AppendLine("isServer=" + g.IsServer + " single=" + g.SinglePlayer + " waitingReady=" + g.WaitingReady);
                sb.AppendLine("totalCheese=" + g.TotalCheese + " left=" + g.CheeseLeft);
                sb.AppendLine("spawnRatA=" + g.SpawnPosition(SRRole.RoleRatA));
            }

            SRLevelDirector dir = FindObjectOfType<SRLevelDirector>();
            sb.AppendLine("director=" + (dir != null));

            foreach (SRRole r in FindObjectsOfType<SRRole>())
            {
                sb.AppendLine("role " + r.Role + " obj=" + r.name + " pos=" + r.transform.position
                              + " owner=" + r.OwnerClientId + " caught=" + r.Caught + " act=" + r.gameObject.activeInHierarchy);
                SRMover m = r.GetComponent<SRMover>();
                sb.AppendLine("   mover=" + (m != null) + " cam=" + (m != null && m.PlayerCamera != null)
                              + " camEnabled=" + (m != null && m.PlayerCamera != null && m.PlayerCamera.enabled));
            }

            foreach (SRCatBot b in FindObjectsOfType<SRCatBot>(true))
                sb.AppendLine("catbot " + b.name + " active=" + b.gameObject.activeInHierarchy + " pos=" + b.transform.position);

            foreach (Camera c in Camera.allCameras)
                sb.AppendLine("cam " + c.name + " pos=" + c.transform.position + " rot=" + c.transform.eulerAngles
                              + " fov=" + c.fieldOfView + " depth=" + c.depth + " enabled=" + c.enabled);

            int cheese = 0;
            foreach (SRCheese ch in FindObjectsOfType<SRCheese>())
            {
                if (cheese < 12) sb.AppendLine("cheese " + ch.name + " pos=" + ch.transform.position);
                cheese++;
            }
            sb.AppendLine("cheeseCount=" + cheese);

            foreach (SRManhole mh in FindObjectsOfType<SRManhole>())
                sb.AppendLine("manhole " + mh.name + " pos=" + mh.transform.position);

            foreach (SRStore st in FindObjectsOfType<SRStore>())
                sb.AppendLine("store #" + st.StoreId + " auto=" + st.IsAuto + " name=" + st.name
                              + " center=" + st.transform.position + " yaw=" + st.transform.eulerAngles.y);

            foreach (SRCheeseStash stash in FindObjectsOfType<SRCheeseStash>())
                sb.AppendLine("stash " + stash.name + " pos=" + stash.transform.position);

            File.WriteAllText("/tmp/gif/probe.txt", sb.ToString());
            Debug.Log("[SRGIF] probe written");
            yield return new WaitForSeconds(0.5f);
            EditorApplication.Exit(0);
        }
    }
}
