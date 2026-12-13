using System;
using Autodesk.Revit.DB;
using RevitDrawingExport.Core;

namespace RevitDrawingExport.Export
{
    /// <summary>
    /// 0.4.0：讀元件的 3D 外框與樓層資訊，用來判斷「剖切面以上的元件為何被 Revit 畫出切面線」
    /// （網頁 GLB 的高度與 Revit 實際高度是否一致、各 Block 的樓層基準是否不同）。
    /// 全部座標為主模型座標、英呎；連結元件的外框已用 RevitLinkInstance.GetTotalTransform() 轉回主模型座標。
    /// 任何一項讀不到就略過該欄，不中斷匯出。
    /// </summary>
    public static class ElementExtent
    {
        public static void Fill(Document doc, Element e, Transform linkXf, ElementRec rec)
        {
            try { ReadBox(e, linkXf, rec); } catch { }
            try { ReadLevel(doc, e, linkXf, rec); } catch { }
            try { ReadWall(doc, e as Wall, rec); } catch { }
            try { if (IsPlanting(e)) rec.Canopy = ReadCanopy(doc, e, linkXf, rec.Bbox3d); } catch { }
        }

        public static bool IsPlanting(Element e)
        {
            try { return e.Category != null && e.Category.BuiltInCategory == BuiltInCategory.OST_Planting; } catch { return false; }
        }

        /// <summary>
        /// 0.7.4：植栽的樹冠資訊。bbox3d 沿用 <paramref name="bbox"/>（已是主模型座標）；沒有就讀一次。
        /// 參數：實例與類型（FamilyInstance 的 Symbol）上名稱像樹冠／直徑的參數（<see cref="CanopyMath.IsCanopyParamName"/>），
        /// 只輸出有值者；Double 參數附原始值（長度＝英呎）與顯示字串，其他型別只附顯示字串。
        /// </summary>
        public static CanopyRec ReadCanopy(Document doc, Element e, Transform linkXf, double[] bbox)
        {
            var c = new CanopyRec { Bbox3d = bbox };
            if (c.Bbox3d == null)
            {
                var tmp = new ElementRec();
                try { ReadBox(e, linkXf, tmp); } catch { }
                c.Bbox3d = tmp.Bbox3d;
            }
            var fi = e as FamilyInstance;
            try
            {
                if (fi != null && fi.Symbol != null)
                {
                    c.Type = fi.Symbol.Name;
                    c.Family = fi.Symbol.Family != null ? fi.Symbol.Family.Name : fi.Symbol.FamilyName;
                }
                else
                {
                    var et = doc.GetElement(e.GetTypeId()) as ElementType;
                    if (et != null) { c.Type = et.Name; c.Family = et.FamilyName; }
                }
            }
            catch { }
            try { CollectCanopyParams(e, "instance", c.Params); } catch { }
            try { if (fi != null && fi.Symbol != null) CollectCanopyParams(fi.Symbol, "type", c.Params); } catch { }
            if (c.Bbox3d == null) c.Note = "讀不到 3D 外框";
            else if (c.Params.Count == 0) c.Note = "實例與類型都沒有名稱像樹冠／直徑的參數，只能用 bbox3d（RPC 外框是否貼近樹冠未驗證）";
            return c;
        }

        private static void CollectCanopyParams(Element owner, string scope, System.Collections.Generic.List<CanopyParam> list)
        {
            foreach (Parameter p in owner.Parameters)
            {
                try
                {
                    var name = p.Definition != null ? p.Definition.Name : null;
                    if (!CanopyMath.IsCanopyParamName(name) || !p.HasValue) continue;
                    var cp = new CanopyParam { Name = name, Scope = scope };
                    try { cp.DataType = p.Definition.GetDataType().TypeId; } catch { }
                    cp.IsLength = cp.DataType != null && cp.DataType.IndexOf(":length-", StringComparison.OrdinalIgnoreCase) >= 0;
                    if (p.StorageType == StorageType.Double) cp.Value = p.AsDouble();
                    else if (p.StorageType == StorageType.Integer) cp.Value = p.AsInteger();
                    try { cp.Display = p.AsValueString() ?? p.AsString(); } catch { }
                    list.Add(cp);
                }
                catch { }
            }
        }

        internal static void ReadBox(Element e, Transform linkXf, ElementRec rec)
        {
            BoundingBoxXYZ bb = e.get_BoundingBox(null);
            if (bb == null) return;
            Transform bt = bb.Transform ?? Transform.Identity;
            double[] mn = { double.MaxValue, double.MaxValue, double.MaxValue };
            double[] mx = { double.MinValue, double.MinValue, double.MinValue };
            for (int i = 0; i < 8; i++)
            {
                var p = new XYZ((i & 1) == 0 ? bb.Min.X : bb.Max.X, (i & 2) == 0 ? bb.Min.Y : bb.Max.Y, (i & 4) == 0 ? bb.Min.Z : bb.Max.Z);
                p = bt.OfPoint(p);
                if (linkXf != null) p = linkXf.OfPoint(p);
                if (p.X < mn[0]) mn[0] = p.X; if (p.Y < mn[1]) mn[1] = p.Y; if (p.Z < mn[2]) mn[2] = p.Z;
                if (p.X > mx[0]) mx[0] = p.X; if (p.Y > mx[1]) mx[1] = p.Y; if (p.Z > mx[2]) mx[2] = p.Z;
            }
            rec.Bbox3d = new[] { mn[0], mn[1], mn[2], mx[0], mx[1], mx[2] };
        }

        private static ElementId LevelIdOf(Element e)
        {
            ElementId id = null;
            try { id = e.LevelId; } catch { }
            if (id != null && id.Value > 0) return id;
            foreach (var bip in new[] { BuiltInParameter.FAMILY_LEVEL_PARAM, BuiltInParameter.SCHEDULE_LEVEL_PARAM, BuiltInParameter.WALL_BASE_CONSTRAINT })
            {
                try
                {
                    var p = e.get_Parameter(bip);
                    if (p != null && p.StorageType == StorageType.ElementId && p.AsElementId().Value > 0) return p.AsElementId();
                }
                catch { }
            }
            return null;
        }

        private static void ReadLevel(Document doc, Element e, Transform linkXf, ElementRec rec)
        {
            var lid = LevelIdOf(e);
            if (lid == null) return;
            var lv = doc.GetElement(lid) as Level;
            if (lv == null) return;
            rec.LevelId = lid.Value;
            rec.LevelName = lv.Name;
            double z = lv.Elevation;
            // 連結模型：標高換成主模型座標（只取 Z 平移，與外框同一座標系）
            if (linkXf != null) z = linkXf.OfPoint(new XYZ(0, 0, z)).Z;
            rec.LevelElevFt = z;
            double? off = null;
            foreach (var bip in new[] { BuiltInParameter.INSTANCE_ELEVATION_PARAM, BuiltInParameter.FAMILY_BASE_LEVEL_OFFSET_PARAM, BuiltInParameter.WALL_BASE_OFFSET })
            {
                try
                {
                    var p = e.get_Parameter(bip);
                    if (p != null && p.StorageType == StorageType.Double && p.HasValue) { off = p.AsDouble(); break; }
                }
                catch { }
            }
            if (off.HasValue) rec.BaseOffsetFt = off.Value;
        }

        private static void ReadWall(Document doc, Wall w, ElementRec rec)
        {
            if (w == null) return;
            try
            {
                var p = w.get_Parameter(BuiltInParameter.WALL_BASE_OFFSET);
                if (p != null && p.HasValue) rec.BaseOffsetFt = p.AsDouble();
            }
            catch { }
            try
            {
                var p = w.get_Parameter(BuiltInParameter.WALL_USER_HEIGHT_PARAM);
                if (p != null && p.HasValue) rec.WallHeightFt = p.AsDouble();
            }
            catch { }
            try
            {
                var p = w.get_Parameter(BuiltInParameter.WALL_HEIGHT_TYPE); // 頂部約束（無效 id＝未連接，用高度）
                if (p != null && p.StorageType == StorageType.ElementId && p.AsElementId().Value > 0)
                {
                    var tl = doc.GetElement(p.AsElementId()) as Level;
                    if (tl != null) { rec.WallTopLevelName = tl.Name; rec.WallTopLevelElevFt = tl.Elevation; }
                }
            }
            catch { }
            try
            {
                var p = w.get_Parameter(BuiltInParameter.WALL_TOP_OFFSET);
                if (p != null && p.HasValue) rec.WallTopOffsetFt = p.AsDouble();
            }
            catch { }
        }
    }
}
