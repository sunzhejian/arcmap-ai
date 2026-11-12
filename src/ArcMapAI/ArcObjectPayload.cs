using System;
using System.Globalization;
using System.Runtime.InteropServices;
using ESRI.ArcGIS.Display;
using ESRI.ArcGIS.esriSystem;

namespace ArcMapAI
{
    // ArcObjects persistence preserves the native symbol class (including
    // cartographic lines and character markers) without guessing a replacement.
    // Payloads are consumed inside the same ArcGIS Desktop process/version.
    internal static class ArcObjectPayload
    {
        internal const int MaximumPayloadBytes = 1024 * 1024;

        public static string ClassId(object source)
        {
            IPersistStream persist = source as IPersistStream;
            if (persist == null) return "";
            Guid guid;
            persist.GetClassID(out guid);
            return guid.ToString("B");
        }

        public static bool TryWrite(object source, out string classId,
            out string base64, out string error)
        {
            classId = "";
            base64 = "";
            error = "";
            IPersistStream persist = source as IPersistStream;
            if (persist == null)
            {
                error = "对象不支持 ArcObjects IPersistStream。";
                return false;
            }
            IMemoryBlobStream stream = null;
            try
            {
                Guid guid;
                persist.GetClassID(out guid);
                stream = new MemoryBlobStreamClass();
                persist.Save(stream, 0);
                object value = null;
                ((IMemoryBlobStreamVariant)stream).ExportToVariant(out value);
                byte[] bytes = value as byte[];
                if (bytes == null || bytes.Length == 0 || bytes.Length > MaximumPayloadBytes)
                {
                    error = "样式载荷为空或超过 1 MB 限制。";
                    return false;
                }
                classId = guid.ToString("B");
                base64 = Convert.ToBase64String(bytes);
                return true;
            }
            catch (Exception ex)
            {
                error = ex.GetBaseException().Message;
                return false;
            }
            finally
            {
                Release(stream);
            }
        }

        // Layout frames can contain a live MapFrame back-reference. Calling
        // IPersistStream.Save directly on such an object recurses in-process.
        // ObjectCopy first rehydrates a detached deep copy, which Save and Load
        // can handle without touching the reference document's live map.
        public static bool TryWriteSafeCopy(object source, out string classId,
            out string base64, out string error)
        {
            object copy = null;
            try
            {
                IObjectCopy copier = new ObjectCopyClass();
                copy = copier.Copy(source);
                if (copy == null)
                {
                    classId = "";
                    base64 = "";
                    error = "ObjectCopy 未返回可用的布局元素副本。";
                    return false;
                }
                return TryWrite(copy, out classId, out base64, out error);
            }
            catch (Exception ex)
            {
                classId = "";
                base64 = "";
                error = "布局元素安全复制失败: " + ex.GetBaseException().Message;
                return false;
            }
            finally
            {
                Release(copy);
            }
        }

        public static object Read(string classId, string base64)
        {
            Guid guid;
            if (!Guid.TryParse(classId ?? "", out guid))
                throw new ArgumentException("样式载荷缺少有效的 ArcObjects CLSID。");
            byte[] bytes;
            try { bytes = Convert.FromBase64String(base64 ?? ""); }
            catch (FormatException ex) { throw new ArgumentException("样式载荷不是有效 Base64。", ex); }
            if (bytes.Length == 0 || bytes.Length > MaximumPayloadBytes)
                throw new ArgumentException("样式载荷为空或超过 1 MB 限制。");
            object instance = null;
            IMemoryBlobStream stream = null;
            bool loaded = false;
            try
            {
                Type type = Type.GetTypeFromCLSID(guid, true);
                instance = Activator.CreateInstance(type);
                IPersistStream persist = instance as IPersistStream;
                if (persist == null)
                    throw new ArgumentException("载荷 CLSID 不是支持的 ArcObjects 持久化对象。");
                stream = new MemoryBlobStreamClass();
                ((IMemoryBlobStreamVariant)stream).ImportFromVariant(bytes);
                persist.Load(stream);
                loaded = true;
                return instance;
            }
            finally
            {
                Release(stream);
                if (!loaded)
                    Release(instance);
            }
        }

        public static string SymbolFamily(ISymbol symbol)
        {
            if (symbol is IMultiLayerMarkerSymbol) return "multi-layer-marker";
            if (symbol is ICharacterMarkerSymbol) return "character-marker";
            if (symbol is ISimpleMarkerSymbol) return "simple-marker";
            if (symbol is IMultiLayerLineSymbol) return "multi-layer-line";
            if (symbol is ICartographicLineSymbol) return "cartographic-line";
            if (symbol is ISimpleLineSymbol) return "simple-line";
            if (symbol is IMultiLayerFillSymbol) return "multi-layer-fill";
            if (symbol is ISimpleFillSymbol) return "simple-fill";
            if (symbol is IMarkerSymbol) return "marker";
            if (symbol is ILineSymbol) return "line";
            if (symbol is IFillSymbol) return "fill";
            if (symbol is ITextSymbol) return "text";
            return symbol == null ? "" : "unsupported";
        }

        public static string ColorToHex(IColor color)
        {
            if (color == null)
                return "";
            int rgb = color.RGB;
            return "#" + (rgb & 0xFF).ToString("X2", CultureInfo.InvariantCulture) +
                ((rgb >> 8) & 0xFF).ToString("X2", CultureInfo.InvariantCulture) +
                ((rgb >> 16) & 0xFF).ToString("X2", CultureInfo.InvariantCulture);
        }

        private static void Release(object value)
        {
            if (value != null && Marshal.IsComObject(value))
            {
                try { Marshal.ReleaseComObject(value); } catch { }
            }
        }
    }
}
