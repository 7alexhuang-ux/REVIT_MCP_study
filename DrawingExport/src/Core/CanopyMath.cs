using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace RevitDrawingExport.Core
{
    /// <summary>0.7.4：植栽（OST_Planting，含 RPC）的樹冠資訊的一個參數值。</summary>
    public sealed class CanopyParam
    {
        public string Name;
        /// <summary>instance＝實例參數；type＝類型參數。</summary>
        public string Scope;
        /// <summary>參數資料型別的 TypeId（例如 autodesk.spec.aec:length-2.0.0），讀不到為 null。</summary>
        public string DataType;
        /// <summary>true＝長度（值為內部單位英呎）。</summary>
        public bool IsLength;
        /// <summary>Double 儲存的原始值（長度＝英呎）；非數字參數為 null。</summary>
        public double? Value;
        /// <summary>Revit 顯示字串（含專案單位，例如「6' - 0"」）。</summary>
        public string Display;
    }

    /// <summary>
    /// 0.7.4：植栽實例的樹冠資訊（供網頁自己合成樹冠圓，不必取自 Revit 答案圖面）。
    /// bbox3d 是 <c>Element.get_BoundingBox(null)</c>（RPC 的外框是否貼近真實樹冠**未驗證**）；params 是名稱含樹冠／直徑類關鍵字的 Double 參數。
    /// </summary>
    public sealed class CanopyRec
    {
        /// <summary>[minX,minY,minZ,maxX,maxY,maxZ]，主模型座標英呎（連結元件已轉回）。</summary>
        public double[] Bbox3d;
        public string Family, Type;
        public List<CanopyParam> Params = new List<CanopyParam>();
        public string Note;

        public JObject ToJObject()
        {
            var o = new JObject();
            if (Bbox3d != null)
            {
                var a = new JArray(); foreach (var v in Bbox3d) a.Add(Math.Round(v, 5));
                o["bbox3d"] = a;
                o["bboxSizeFt"] = new JArray(Math.Round(Bbox3d[3] - Bbox3d[0], 5), Math.Round(Bbox3d[4] - Bbox3d[1], 5), Math.Round(Bbox3d[5] - Bbox3d[2], 5));
                o["bboxCenterXy"] = new JArray(Math.Round((Bbox3d[0] + Bbox3d[3]) / 2, 5), Math.Round((Bbox3d[1] + Bbox3d[4]) / 2, 5));
            }
            o["family"] = Family; o["type"] = Type;
            var ps = new JArray();
            foreach (var p in Params)
            {
                var po = new JObject { ["name"] = p.Name, ["scope"] = p.Scope, ["dataType"] = p.DataType, ["isLength"] = p.IsLength };
                po["valueFt"] = p.IsLength && p.Value.HasValue ? (JToken)Math.Round(p.Value.Value, 5) : JValue.CreateNull();
                po["value"] = p.Value.HasValue ? (JToken)Math.Round(p.Value.Value, 5) : JValue.CreateNull();
                po["display"] = p.Display;
                ps.Add(po);
            }
            o["params"] = ps;
            // 0.7.22：明確的 Radius／Trunk Radius（參數名稱完全相符，不分大小寫；實例參數優先於類型參數；長度，英呎）
            var rad = CanopyMath.PickLengthByName(Params, "Radius");
            var trunk = CanopyMath.PickLengthByName(Params, "Trunk Radius");
            o["radiusFt"] = rad.HasValue ? (JToken)Math.Round(rad.Value, 5) : JValue.CreateNull();
            o["trunkRadiusFt"] = trunk.HasValue ? (JToken)Math.Round(trunk.Value, 5) : JValue.CreateNull();
            if (Note != null) o["note"] = Note;
            return o;
        }
    }

    /// <summary>0.7.4：樹冠參數名稱判斷（純函式，可單元測試）。</summary>
    public static class CanopyMath
    {
        // 英文關鍵字（不分大小寫、子字串）；中文關鍵字。官方文件沒有 RPC 植栽的參數清單，這組是經驗關鍵字，實機未驗證。
        private static readonly string[] EnKeys = { "canopy", "crown", "spread", "diameter", "radius", "dia." };
        private static readonly string[] ZhKeys = { "樹冠", "冠幅", "冠徑", "冠", "直徑", "徑", "半徑", "幅" };

        /// <summary>
        /// 0.7.22：取名稱「完全相符」（不分大小寫、去頭尾空白）的長度參數值（英呎）。實例參數（scope＝instance）優先於類型參數；
        /// 不是長度、沒有值的略過；找不到回 null。用來取 RPC 植栽的 Radius（樹冠半徑）與 Trunk Radius（樹幹半徑）。
        /// </summary>
        public static double? PickLengthByName(IEnumerable<CanopyParam> ps, string exactName)
        {
            if (ps == null || string.IsNullOrWhiteSpace(exactName)) return null;
            double? typeVal = null;
            foreach (var p in ps)
            {
                if (p == null || !p.IsLength || !p.Value.HasValue || p.Name == null) continue;
                if (!string.Equals(p.Name.Trim(), exactName.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
                if (string.Equals(p.Scope, "instance", StringComparison.OrdinalIgnoreCase)) return p.Value;
                if (!typeVal.HasValue) typeVal = p.Value;
            }
            return typeVal;
        }

        /// <summary>參數名稱是否像樹冠大小（樹冠／冠幅／直徑／半徑／Canopy／Crown／Spread／Diameter／Radius）。</summary>
        public static bool IsCanopyParamName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return false;
            foreach (var k in EnKeys) if (name.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            foreach (var k in ZhKeys) if (name.IndexOf(k, StringComparison.Ordinal) >= 0) return true;
            return false;
        }
    }
}
