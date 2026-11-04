using ESRI.ArcGIS.Desktop.AddIns;
using ESRI.ArcGIS.esriSystem;
using ESRI.ArcGIS.Framework;

namespace ArcMapAI
{
    public class OpenAiPanelButton : ESRI.ArcGIS.Desktop.AddIns.Button
    {
        private IDockableWindow _window;

        protected override void OnClick()
        {
            EnsureWindow();
            if (_window != null)
                _window.Show(!_window.IsVisible());
        }

        protected override void OnUpdate()
        {
            Checked = _window != null && _window.IsVisible();
            Enabled = ArcMap.Document != null;
        }

        private void EnsureWindow()
        {
            if (_window != null || ArcMap.DockableWindowManager == null)
                return;
            UID id = new UIDClass();
            id.Value = "ArcMapAI_AiDockableWindow";
            _window = ArcMap.DockableWindowManager.GetDockableWindow(id);
        }
    }
}
