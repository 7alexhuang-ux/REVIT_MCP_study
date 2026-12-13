using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Newtonsoft.Json.Linq;
using RevitDrawingExport.Core;

namespace RevitDrawingExport.Export
{
    /// <summary>0.7.9：TagExporter／DimensionExporter 共用的小工具（座標轉換與元件摘要），全部唯讀。座標慣例同 GridExporter：世界 XY（公尺）＋視圖座標 uv（公尺）。</summary>
    internal static class AnnotationExportCommon
    {
        public const double FtToM = 0.3048;

        public static string SafeName(Element e) { try { return e != null ? e.Name : null; } catch { return null; } }
        public static string SafeUid(Element e) { try { return e != null ? e.UniqueId : null; } catch { return null; } }
        public static double Round(double d, int n = 6) { return Math.Round(d, n); }

        /// <summary>世界座標 XY（公尺）。</summary>
        public static JArray Xy(XYZ p) { return p == null ? null : new JArray(Round(p.X * FtToM), Round(p.Y * FtToM)); }

        /// <summary>視圖座標 uv（公尺；u 向右、v 向上，相對視圖原點，與 export_view_2d 同座標系）。</summary>
        public static JArray Uv(XYZ p, ViewFrame frame)
        {
            if (p == null || frame == null) return null;
            double u, v, w;
            frame.Project(new Vec3(p.X, p.Y, p.Z), out u, out v, out w);
            return new JArray(Round(u * FtToM), Round(v * FtToM));
        }

        /// <summary>同一點的 {xy, uv} 物件；p 為 null 回 JValue null。</summary>
        public static JToken Pt(XYZ p, ViewFrame frame)
        {
            if (p == null) return JValue.CreateNull();
            return new JObject { ["xy"] = Xy(p), ["uv"] = Uv(p, frame) };
        }

        /// <summary>讀取屬性時取不到（API 丟例外）一律回 null，不讓單一欄位打斷整份匯出。</summary>
        public static T? Try<T>(Func<T> f) where T : struct { try { return f(); } catch { return null; } }
        public static T TryRef<T>(Func<T> f) where T : class { try { return f(); } catch { return null; } }

        public static JToken Num(double? v, int digits = 6) { return v.HasValue && !double.IsNaN(v.Value) ? (JToken)Round(v.Value, digits) : JValue.CreateNull(); }
        public static JToken Str(string s) { return s == null ? JValue.CreateNull() : (JToken)s; }
        public static JToken Bool(bool? b) { return b.HasValue ? (JToken)b.Value : JValue.CreateNull(); }

        public static string BicName(Category c)
        {
            try { if (c == null) return null; var id = c.Id.Value; return id < 0 ? ((BuiltInCategory)(int)id).ToString() : null; } catch { return null; }
        }

        /// <summary>元件摘要：id／uniqueId／類別／族群／類型名（連結模型內的元件另放 linkInstanceId）。找不到元件回 null。</summary>
        public static JObject ElementBrief(Document doc, ElementId id, ElementId linkedId)
        {
            Document d = doc; ElementId eid = id;
            var o = new JObject();
            if (linkedId != null && linkedId.Value > 0)
            {
                // 連結模型：id 是 RevitLinkInstance，linkedId 是連結文件內的元件
                o["linkInstanceId"] = id.Value; o["linkedElementId"] = linkedId.Value;
                try
                {
                    var li = doc.GetElement(id) as RevitLinkInstance;
                    var ld = li != null ? li.GetLinkDocument() : null;
                    if (ld == null) return o;
                    d = ld; eid = linkedId;
                }
                catch { return o; }
            }
            Element e = null;
            try { e = d.GetElement(eid); } catch { }
            if (e == null) { o["id"] = eid != null ? (JToken)eid.Value : JValue.CreateNull(); o["missing"] = true; return o; }
            o["id"] = e.Id.Value; o["uniqueId"] = SafeUid(e);
            try { if (e.Category != null) { o["category"] = e.Category.Name; var b = BicName(e.Category); if (b != null) o["bic"] = b; } } catch { }
            try
            {
                var tid = e.GetTypeId();
                if (tid != null && tid.Value > 0)
                {
                    var t = d.GetElement(tid) as ElementType;
                    if (t != null) { o["typeId"] = t.Id.Value; o["typeName"] = SafeName(t); try { o["familyName"] = t.FamilyName; } catch { } }
                }
            }
            catch { }
            try { if (e is Level) o["elevationM"] = Round(((Level)e).Elevation * FtToM); } catch { }
            return o;
        }

        /// <summary>名稱（不分大小寫）→ 參數的字典。</summary>
        public static Dictionary<string, Parameter> ParamMap(Element e)
        {
            var d = new Dictionary<string, Parameter>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (Parameter p in e.Parameters)
                {
                    try { string n = p.Definition != null ? p.Definition.Name : null; if (!string.IsNullOrEmpty(n) && !d.ContainsKey(n)) d[n] = p; } catch { }
                }
            }
            catch { }
            return d;
        }

        /// <summary>全部參數 → <c>{名稱:{storage,value|id,display}}</c>（Double 為 Revit 內部單位英呎／弧度，display 為 UI 顯示字串）。</summary>
        public static JObject DumpParams(Dictionary<string, Parameter> m)
        {
            var o = new JObject();
            foreach (var kv in m.OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                var p = kv.Value;
                try
                {
                    var po = new JObject { ["storage"] = p.StorageType.ToString() };
                    switch (p.StorageType)
                    {
                        case StorageType.String: po["value"] = p.AsString(); break;
                        case StorageType.Integer: po["value"] = p.AsInteger(); break;
                        case StorageType.Double: po["value"] = Round(p.AsDouble(), 8); break;
                        case StorageType.ElementId: po["id"] = p.AsElementId().Value; break;
                    }
                    try { var dv = p.AsValueString(); if (dv != null) po["display"] = dv; } catch { }
                    o[kv.Key] = po;
                }
                catch { }
            }
            return o;
        }

        /// <summary>一個參數的「樣式值」：Double→{ft, mm, display}、ElementId→{id, name}、Integer／String 原值；沒有則回 null。</summary>
        public static JToken StyleValue(Document doc, Parameter p)
        {
            if (p == null) return null;
            try
            {
                var o = new JObject();
                switch (p.StorageType)
                {
                    case StorageType.Double: { double v = p.AsDouble(); o["ft"] = Round(v, 8); o["mm"] = Round(v * 304.8, 4); break; }
                    case StorageType.Integer: o["value"] = p.AsInteger(); break;
                    case StorageType.String: o["value"] = p.AsString(); break;
                    case StorageType.ElementId:
                        {
                            var id = p.AsElementId(); o["id"] = id.Value;
                            if (id.Value > 0) o["name"] = SafeName(doc.GetElement(id));
                            break;
                        }
                }
                try { var dv = p.AsValueString(); if (dv != null) o["display"] = dv; } catch { }
                return o;
            }
            catch { return null; }
        }
    }
}
