using System;
using System.Windows.Forms;
using ESRI.ArcGIS.Desktop.AddIns;

namespace ArcMapAI
{
    public class AiBridgeExtension : Extension
    {
        public static BridgeServer Server { get; private set; }

        // The dockable window owns the UI dispatcher. No listener or Windows control
        // is created while ArcMap is starting or while the AI panel is closed.
        public static bool EnsureStarted(Control dispatcher)
        {
            if (Server != null)
                return true;
            if (dispatcher == null)
                return false;
            BridgeServer server = new BridgeServer();
            try
            {
                server.Start(dispatcher);
                Server = server;
                return true;
            }
            catch (Exception ex)
            {
                try { server.Stop(); } catch { }
                AppLog.Error("bridge-startup", ex);
                MessageBox.Show("ArcMap AI 本地桥启动失败：\n" + ex.GetBaseException().Message + "\n\n请查看日志：\n" + AppLog.LogFile, "ArcMap AI", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
        }

        public static void StopBridge()
        {
            BridgeServer server = Server;
            Server = null;
            try { if (server != null) server.Stop(); } catch { }
        }

        protected override void OnShutdown()
        {
            StopBridge();
            base.OnShutdown();
        }
    }
}
