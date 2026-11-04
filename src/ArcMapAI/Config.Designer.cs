using System.Collections.Generic;
using ESRI.ArcGIS.ArcMapUI;
using ESRI.ArcGIS.Desktop.AddIns;
using ESRI.ArcGIS.Framework;

namespace ArcMapAI
{
    internal static class ArcMap
    {
        private static IApplication s_app;

        public static IApplication Application
        {
            get
            {
                if (s_app == null)
                    s_app = Internal.AddInStartupObject.GetHook<IApplication>();
                return s_app;
            }
        }

        public static IMxDocument Document
        {
            get { return Application == null ? null : Application.Document as IMxDocument; }
        }

        public static IMxApplication ThisApplication
        {
            get { return Application as IMxApplication; }
        }

        public static IDockableWindowManager DockableWindowManager
        {
            get { return Application as IDockableWindowManager; }
        }
    }
}

namespace ArcMapAI.Internal
{
    [StartupObject]
    [global::System.Diagnostics.DebuggerNonUserCode]
    [global::System.Runtime.CompilerServices.CompilerGenerated]
    public sealed class AddInStartupObject : AddInEntryPoint
    {
        private static AddInStartupObject s_host;
        private List<object> m_hooks;

        public AddInStartupObject() { }

        protected override bool Initialize(object hook)
        {
            bool createSingleton = s_host == null;
            if (createSingleton)
            {
                s_host = this;
                m_hooks = new List<object>();
                m_hooks.Add(hook);
            }
            else if (!s_host.m_hooks.Contains(hook))
            {
                s_host.m_hooks.Add(hook);
            }
            return createSingleton;
        }

        protected override void Shutdown()
        {
            s_host = null;
            m_hooks = null;
        }

        internal static T GetHook<T>() where T : class
        {
            if (s_host != null)
            {
                foreach (object hook in s_host.m_hooks)
                {
                    if (hook is T)
                        return hook as T;
                }
            }
            return null;
        }
    }
}
