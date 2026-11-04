using System;
using System.Windows.Forms;
using ESRI.ArcGIS.Desktop.AddIns;

namespace ArcMapAI
{
    public class AiBridgeExtension : Extension
    {
        private static string LogFile
        {
            get { return System.IO.Path.Combine(BridgeServer.DataDirectory, "startup.log"); }
        }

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
                Log(ex);
                MessageBox.Show("ArcMap AI 本地桥启动失败：\n" + ex.GetBaseException().Message + "\n\n请查看日志：\n" + LogFile, "ArcMap AI", MessageBoxButtons.OK, MessageBoxIcon.Error);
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

        private static void Log(Exception ex)
        {
            try
            {
                System.IO.Directory.CreateDirectory(BridgeServer.DataDirectory);
                System.IO.File.AppendAllText(LogFile, DateTime.Now.ToString("s") + " " + ex + Environment.NewLine);
            }
            catch { }
        }
    }
}
