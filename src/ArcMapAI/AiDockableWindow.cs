using System;

namespace ArcMapAI
{
    public class AiDockableWindow : ESRI.ArcGIS.Desktop.AddIns.DockableWindow
    {
        private AiChatControl _control;

        protected override IntPtr OnCreateChild()
        {
            _control = new AiChatControl();
            IntPtr handle = _control.Handle;
            AiBridgeExtension.EnsureStarted(_control);
            _control.RefreshBridgeStatus();
            return handle;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                AiBridgeExtension.StopBridge();
                if (_control != null)
                    _control.Dispose();
            }
            _control = null;
            base.Dispose(disposing);
        }
    }
}
