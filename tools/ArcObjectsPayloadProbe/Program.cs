using System;
using System.IO;
using ESRI.ArcGIS.Carto;
using ESRI.ArcGIS.esriSystem;

namespace ArcObjectsPayloadProbe
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            if (args.Length < 1)
            {
                Console.Error.WriteLine("usage: ArcObjectsPayloadProbe.exe <reference.mxd>");
                return 2;
            }
            string path = Path.GetFullPath(args[0]);
            bool copyMode = args.Length > 1 && args[1] == "copy";
            try
            {
                ESRI.ArcGIS.RuntimeManager.Bind(ESRI.ArcGIS.ProductCode.Desktop);
                IAoInitialize initialize = new AoInitializeClass();
                esriLicenseStatus status = initialize.Initialize(
                    esriLicenseProductCode.esriLicenseProductCodeBasic);
                Log("license=" + status);
            }
            catch (Exception ex)
            {
                Log("license-init-error=" + ex.GetBaseException().Message);
            }

            IMapDocument document = new MapDocumentClass();
            try
            {
                document.Open(path, "");
                IPageLayout pageLayout = document.PageLayout;
                IGraphicsContainer container = (IGraphicsContainer)pageLayout;
                container.Reset();
                IElement element;
                int index = 0;
                while ((element = container.Next()) != null)
                {
                    string name = "";
                    IElementProperties properties = element as IElementProperties;
                    if (properties != null)
                        name = properties.Name ?? "";
                    string type = element is IMapFrame ? "MapFrame" :
                        element is IMapSurroundFrame ? "MapSurroundFrame" :
                        element is ITextElement ? "TextElement" : "Element";
                    Log("ELEMENT " + index + " type=" + type + " name=" + name);
                    IMapSurroundFrame surroundFrame = element as IMapSurroundFrame;
                    if (copyMode)
                    {
                        if (!(element is IMapFrame))
                            ProbeSafeCopy("  FRAME_SAFE_COPY", element);
                    }
                    else
                    {
                        if (!(element is IMapFrame))
                            Probe("  FRAME", element);
                        if (surroundFrame != null && surroundFrame.MapSurround != null)
                            Probe("  SURROUND", surroundFrame.MapSurround);
                    }
                    index++;
                }
                Log("PROBE_DONE elements=" + index);
                return 0;
            }
            catch (Exception ex)
            {
                Log("PROBE_FAILED " + ex);
                return 1;
            }
            finally
            {
                try { document.Close(); } catch { }
            }
        }

        private static void ProbeSafeCopy(string label, object source)
        {
            IMemoryBlobStream saveStream = null;
            IMemoryBlobStream loadStream = null;
            try
            {
                IObjectCopy copier = new ObjectCopyClass();
                object copy = copier.Copy(source);
                IPersistStream persist = copy as IPersistStream;
                if (persist == null)
                {
                    Log(label + " COPY_NO_PERSIST");
                    return;
                }
                Guid classId;
                persist.GetClassID(out classId);
                saveStream = new MemoryBlobStreamClass();
                persist.Save(saveStream, 0);
                object variant;
                ((IMemoryBlobStreamVariant)saveStream).ExportToVariant(out variant);
                byte[] bytes = variant as byte[];
                Log(label + " SAVE_OK bytes=" + (bytes == null ? -1 : bytes.Length) +
                    " clsid=" + classId.ToString("B"));
                if (bytes == null)
                    return;

                Type type = Type.GetTypeFromCLSID(classId, true);
                object instance = Activator.CreateInstance(type);
                IPersistStream loadedPersist = instance as IPersistStream;
                if (loadedPersist == null)
                {
                    Log(label + " LOAD_NO_PERSIST");
                    return;
                }
                loadStream = new MemoryBlobStreamClass();
                ((IMemoryBlobStreamVariant)loadStream).ImportFromVariant(bytes);
                loadedPersist.Load(loadStream);
                IElement loadedElement = instance as IElement;
                IMapSurroundFrame loadedSurround = instance as IMapSurroundFrame;
                IElementProperties2 props = instance as IElementProperties2;
                Log(label + " LOAD_OK element=" + (loadedElement != null) +
                    " surround=" + (loadedSurround != null) +
                    " map_surround=" + (loadedSurround != null && loadedSurround.MapSurround != null) +
                    " custom_property_supported=" + (props != null));
            }
            catch (Exception ex)
            {
                Log(label + " ERROR " + ex.GetBaseException().Message);
            }
            finally
            {
                foreach (object stream in new object[] { saveStream, loadStream })
                {
                    if (stream != null)
                    {
                        try
                        {
                            System.Runtime.InteropServices.Marshal.ReleaseComObject(stream);
                        }
                        catch { }
                    }
                }
            }
        }

        private static void ProbeClone(string label, object source)
        {
            IClone cloneable = source as IClone;
            Log(label + " supports_IClone=" + (cloneable != null));
            if (cloneable != null)
            {
                try
                {
                    IClone clone = cloneable.Clone();
                    Log(label + " clone_ok=" + (clone != null));
                    Probe(label + " CLONE_SAVE", clone);
                }
                catch (Exception ex)
                {
                    Log(label + " CLONE_ERROR " + ex.GetBaseException().Message);
                }
            }
            try
            {
                IObjectCopy copier = new ObjectCopyClass();
                object copied = copier.Copy(source);
                Log(label + " object_copy_ok=" + (copied != null));
                Probe(label + " OBJECT_COPY_SAVE", copied);
            }
            catch (Exception ex)
            {
                Log(label + " OBJECT_COPY_ERROR " + ex.GetBaseException().Message);
            }
        }

        private static void Probe(string label, object source)
        {
            IPersistStream persist = source as IPersistStream;
            Log(label + " supports_IPersistStream=" + (persist != null));
            if (persist == null)
                return;
            IMemoryBlobStream stream = null;
            try
            {
                Guid classId;
                persist.GetClassID(out classId);
                Log(label + " clsid=" + classId.ToString("B"));
                stream = new MemoryBlobStreamClass();
                Log(label + " before_Save");
                persist.Save(stream, 0);
                Log(label + " after_Save");
                object value;
                ((IMemoryBlobStreamVariant)stream).ExportToVariant(out value);
                byte[] bytes = value as byte[];
                Log(label + " payload_bytes=" + (bytes == null ? -1 : bytes.Length));
            }
            catch (Exception ex)
            {
                Log(label + " ERROR " + ex.GetBaseException().Message);
            }
            finally
            {
                if (stream != null)
                {
                    try { System.Runtime.InteropServices.Marshal.ReleaseComObject(stream); }
                    catch { }
                }
            }
        }

        private static void Log(string message)
        {
            Console.WriteLine(message);
            Console.Out.Flush();
        }
    }
}
