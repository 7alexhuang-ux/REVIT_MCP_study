using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Newtonsoft.Json;

namespace RevitDrawingExport.Core
{
    /// <summary>JSON schema 版本；格式變更時遞增並更新 docs/schema.md。</summary>
    public static class SchemaInfo
    {
        public const string Name = "revit-drawing2d";
        public const int Version = 1;
    }

    /// <summary>
    /// 紙面英呎 → 毫米。假設 LineProperties.LineWidth／LinePatternSegment.Length 為紙面英呎（Revit 內部長度單位）：
    /// 官方文件未標單位，實測前這是假設；compare.py 會用 PDF 向量線寬驗證，不符時改單位。
    /// 該值已由 Revit 依視圖比例換算，不需再乘比例。
    /// </summary>
    public static class PaperMm
    {
        public const double MmPerFoot = 304.8;
        public static double ToMm(double paperFeet) { return paperFeet * MmPerFoot; }
    }

    public sealed class ViewInfo
    {
        public long Id;
        public string UniqueId;
        public string Name;
        public string ViewType;
        public int Scale;
        public Vec3 Origin, Right, Up, ViewDir;
        /// <summary>裁剪框（u,v 座標，英呎）；無裁剪框為 null。長度 4：minU,minV,maxU,maxV。</summary>
        public double[] CropUv;
        public bool CropActive;
        public string DisplayStyle;
        public string DocTitle;
        /// <summary>平面視圖的實際 View Range（無論有沒有覆寫都記）；非平面為 null。</summary>
        public ViewRangeRec ViewRange;
        /// <summary>0.7.16：viewRangeOverride 時，視圖「改之前」的原始 View Range（<see cref="ViewRange"/> 是匯出當下＝已套要求值的值）；沒用 viewRangeOverride 為 null。</summary>
        public ViewRangeRec ViewRangeOriginal;
        /// <summary>0.7.16：viewRangeOverride 的要求值與結果（是否套用、RollBack 後是否還原…）；沒用為 null。</summary>
        public ViewRangeOverrideRec ViewRangeOverride;
        /// <summary>剖面／立面的實際剖面框；非剖面為 null。</summary>
        public SectionBoxRec Section;
        /// <summary>0.7.3：剖面覆寫（section 參數）的實際套用報告：用什麼方式、要求值、實際讀回值、差異；沒有剖面覆寫為 null。</summary>
        public SectionOverrideRec SectionOverride;
        /// <summary>true＝匯出的是臨時複製視圖（已套覆寫，匯出後 RollBack）。</summary>
        public bool UsedTempView;
        /// <summary>0.7.5：臨時視圖是否已確實 RollBack（含重試）且模型元件數不變；null＝未用臨時視圖或尚未判定。false＝文件可能殘留暫存視圖，呼叫端應視為失敗。</summary>
        public bool? RolledBack;
        /// <summary>0.7.5：臨時視圖自身的元素（暫存剖面線）被排除的次數；來源視圖自己的剖面線不受影響。</summary>
        public int TempViewSelfSkipped;
        /// <summary>覆寫參數與實際套用結果的文字紀錄（含失敗項）。</summary>
        public List<string> OverrideLog = new List<string>();
        public long SourceViewId = -1;
        /// <summary>0.4.0：來源視圖若是相依視圖（View.GetPrimaryViewId 有效）＝主視圖 id／名稱；相依視圖的 Plan Region 屬於主視圖。</summary>
        public long PrimaryViewId = -1;
        public string PrimaryViewName;
        /// <summary>0.4.0：平面視圖的 Underlay（底圖）樓層 id（ViewPlan.GetUnderlayBaseLevel／GetUnderlayTopLevel），無為 -1。</summary>
        public long UnderlayBaseLevelId = -1, UnderlayTopLevelId = -1;
        public string UnderlayBaseLevelName, UnderlayTopLevelName;
    }

    /// <summary>
    /// 0.7.16：export_view_2d 的 viewRangeOverride 結果。要求值是「相對視圖 GenLevel 的偏移（英呎）」，順序 [top, cut, bottom, viewDepth]，null＝沒要求（不改）。
    /// </summary>
    public sealed class ViewRangeOverrideRec
    {
        public double?[] RequestedOffsetFt = new double?[4];
        /// <summary>true＝改完讀回的 View Range 等於要求值（匯出是在這個範圍下做的）。</summary>
        public bool Applied;
        /// <summary>RollBack 之後重新讀回的 View Range 與原值相同＝true；null＝尚未核對。</summary>
        public bool? Restored;
        /// <summary>為了能改 View Range 而暫時脫離視圖樣板（RollBack 會還原）。</summary>
        public bool TemplateDetached;
        /// <summary>0.7.21：planRegions 選項："ignore"（預設）｜"follow"（暫時移除視圖擁有的 Plan Region，匯出後隨 RollBack 還原）。</summary>
        public string PlanRegionsMode = "ignore";
        /// <summary>0.7.21：follow 時被暫時移除的 Plan Region 元件 id（含相依視圖的主視圖所擁有者）。</summary>
        public List<long> RegionsRemoved = new List<long>();
        /// <summary>0.7.21：RollBack 後重新收集的 Plan Region id 與移除前相同＝true；null＝沒用 follow、不適用。</summary>
        public bool? RegionsRestored;
        public List<string> Notes = new List<string>();
    }

    /// <summary>View Range 的一個平面：參照樓層＋偏移＝絕對高度（英呎，Revit 內部座標）。</summary>
    public sealed class PlaneRec
    {
        public string Name;          // top｜cut｜bottom｜viewDepth
        /// <summary>level｜unlimited｜levelAbove｜levelBelow</summary>
        public string Mode = "level";
        public long LevelId = -1;
        public string LevelName;
        public double LevelElevFt;
        public double OffsetFt;
        public bool HasAbs;
        public double AbsFt;
        /// <summary>0.3.0：連結視圖的 View Range 轉回「主模型座標」後的絕對高度（link 的 Transform 套用到 AbsFt）；只有連結視圖的 View Range 才有。</summary>
        public bool HasHostAbs;
        public double HostAbsFt;
    }

    public sealed class ViewRangeRec
    {
        public long GenLevelId = -1;
        public string GenLevelName;
        public double GenLevelElevFt;
        public List<PlaneRec> Planes = new List<PlaneRec>();
    }

    public sealed class SectionBoxRec
    {
        public Vec3 Origin, Right, Up, ViewDir;
        public double MinX, MinY, MinZ, MaxX, MaxY, MaxZ;  // 剖面框局部座標（英呎）
        public string FarClipMode;      // none｜clip｜clipNoLine｜unknown
        public double FarClipOffsetFt;
        public bool HasFarClip;
    }

    /// <summary>
    /// 0.7.3：剖面覆寫報告。0.7.2 以前改 CropBox.Transform（Revit 忽略）；0.7.3 改用 ViewSection.CreateSection 建暫存剖面（匯出後 RollBack）。
    /// 長度單位英呎（Ft）與公釐（Mm）並列；來源值（Source）與實際值（Applied）都是暫存視圖讀回的 CropBox，呼叫端自行核對。
    /// </summary>
    public sealed class SectionOverrideRec
    {
        public string Mode;                  // createSection
        public string ViewFamilyTypeUsed;    // 暫存剖面用的 ViewFamilyType 名稱
        public bool TypeFallback;            // true＝來源視圖的類型不是 Section 家族（例如立面、詳圖），改用第一個 Section 類型
        public string RequestedJson;         // 呼叫端傳入的 section 物件（原樣）
        public SectionBoxRec Source;         // 來源視圖的剖面框
        public SectionBoxRec Applied;        // 暫存視圖實際讀回的剖面框
        public double OriginRequestedDeltaMm = double.NaN;   // 實際 origin 與「預期 origin」的距離（預期＝originMm 或來源 origin）
        public double ViewDirDot = double.NaN;               // 實際 viewDir 與預期 viewDir 的內積（1＝同向，−1＝反向）
        public double ShiftAlongSourceViewDirFt = double.NaN; // 實際近面中心相對來源近面中心，沿來源 viewDir 的位移（英呎）
        public double FarClipDepthFt = double.NaN;           // 實際遠裁深度（近面到遠面距離，英呎）
        public double FarClipDepthRequestedFt = double.NaN;  // 要求的 farClipOffsetMm（英呎），未要求為 NaN
        public bool? RolledBack;             // 0.7.5：暫存剖面是否已確實 RollBack（含重試一次）且元件數不變；false＝文件可能殘留，呼叫端應視為失敗
        public int TemplateApplied;          // 1＝已複製來源視圖的屬性（詳細程度／V-G 覆寫／樣板設定／相位）
        public int HiddenElementsCopied;     // 複製到暫存視圖的「在視圖中隱藏」元件數
        public int HiddenElementsScanned;
        public bool HiddenScanTimedOut;
        public bool OriginMatches, ViewDirMatches, FarClipMatches;   // 與要求值的吻合（容差：origin 0.5 mm、viewDir 內積 ≥ 0.99999、遠裁 0.5 mm）
        public List<string> Notes = new List<string>();
    }

    public sealed class ElementRec
    {
        public int Index;
        public long Id;
        public string Uid;
        public string Cat;
        public string Bic;
        public string Family;
        public string Type;
        public bool IsAnnotation;
        public long LinkInstanceId = -1;
        public string LinkInstanceUid;
        public string LinkName;
        /// <summary>0.3.0：元件所在文件的標題（主模型或連結文件）。</summary>
        public string DocTitle;
        /// <summary>0.3.0：Element.UniqueId 讀不到（空字串）或元件取不到時，uid 改填合成值 "&lt;連結實例uid或host&gt;#&lt;id&gt;"，並標 true。</summary>
        public bool UidSynthetic;
        /// <summary>0.3.0：視圖專屬元件（OwnerViewId 有效）所屬的視圖；連結元件指的是連結文件內的視圖。</summary>
        public long OwnerViewId = -1;
        public string OwnerViewName, OwnerViewType;
        /// <summary>類別在物件樣式的切面／投影線寬筆號（1–16），未取得為 -1。</summary>
        public int CatCutPen = -1, CatProjPen = -1;
        /// <summary>此元件在本視圖是否半色調（元件覆寫／類別覆寫／過濾器覆寫任一為 true）。</summary>
        public bool Halftone;
        /// <summary>FilledRegion 的填充樣式（型別的前景／背景圖樣與顏色）。</summary>
        public FillStyleRec Fill;
        /// <summary>視圖中對此元件的填充覆寫（元件層級 OverrideGraphicSettings 的切面／表面前景背景）。</summary>
        public FillStyleRec FillOverride;
        /// <summary>視圖中對此元件「類別」的切面填充覆寫（Visibility/Graphics 類別覆寫）。</summary>
        public FillStyleRec CatFillOverride;
        /// <summary>元件使用的材料（最多 6 個）與其切面／表面填充圖樣。</summary>
        public List<MaterialFillRec> Materials = new List<MaterialFillRec>();
        /// <summary>FamilyInstance 的放置變換與型別識別（0.2.0）；非 FamilyInstance 為 null。</summary>
        public InstanceXformRec Xform;
        /// <summary>0.4.0：元件 3D 外框 [minX,minY,minZ,maxX,maxY,maxZ]（主模型座標，英呎；連結元件已轉回主模型座標）；讀不到為 null。</summary>
        public double[] Bbox3d;
        /// <summary>0.4.0：元件所屬樓層（Element.LevelId 或族群樓層參數）與其標高（主模型座標，英呎）；沒有為 -1。</summary>
        public long LevelId = -1;
        public string LevelName;
        public double? LevelElevFt;
        /// <summary>0.4.0：相對樓層的偏移（牆＝底部偏移；族群＝離樓層高程），英呎。</summary>
        public double? BaseOffsetFt;
        /// <summary>0.4.0：牆的頂部約束樓層、頂部偏移與未連接高度（英呎，樓層標高為該文件座標）。</summary>
        public string WallTopLevelName;
        public double? WallTopLevelElevFt, WallTopOffsetFt, WallHeightFt;
        /// <summary>0.7.4：植栽（OST_Planting，含 RPC）的樹冠資訊（外框、型別名、樹冠／直徑類參數）；其他類別為 null。</summary>
        public CanopyRec Canopy;
    }

    /// <summary>FamilyInstance 的 GetTotalTransform 與翻轉旗標（族群符號的實例變換）。</summary>
    public sealed class InstanceXformRec
    {
        public Vec3 Origin, BasisX, BasisY, BasisZ;
        public bool FacingFlipped, HandFlipped, Mirrored;
        public long TypeId = -1;
        public string TypeUniqueId, FamilyName, TypeName;
        public long HostId = -1;
    }

    /// <summary>Plan Region（OST_PlanRegion）：邊界與各自的 View Range。</summary>
    public sealed class PlanRegionRec
    {
        public long Id;
        public string Uid;
        public string Name;
        /// <summary>邊界迴圈，每個為 x0,y0,x1,y1,...（模型座標英呎，已細分曲線）。</summary>
        public List<double[]> Loops = new List<double[]>();
        /// <summary>同上，改成視圖座標 u,v（英呎）。</summary>
        public List<double[]> LoopsUv = new List<double[]>();
        /// <summary>true＝沒讀到 Sketch，邊界是 BoundingBox 外框。</summary>
        public bool BoundaryApprox;
        public string BoundarySource;   // sketch｜bbox｜none
        public double SketchZ = double.NaN;
        /// <summary>PLAN_REGION_VIEW_RANGE 參數的原始值（API 沒有 PlanViewRange 取得途徑，見 docs/schema.md）。</summary>
        public string VrStorage, VrString, VrValueString;
        public long VrElementId = -1;
        public int VrInteger = int.MinValue;
        /// <summary>解析後的 View Range；null＝沒有可靠作法取得。</summary>
        public ViewRangeRec ViewRange;
        public string ViewRangeNote;
        /// <summary>0.7.0：探針法量得的實際 View Range（PlanRegionProbe）；未探測為 null。</summary>
        public object ViewRangeProbed;
        /// <summary>0.3.0：host＝主模型的 Plan Region；link＝來自連結模型（邊界已用連結 Transform 轉回主模型座標）。</summary>
        public string Source = "host";
        /// <summary>0.3.0：link 來源才有——linkedView＝由連結視圖（GetLinkOverrides 的 LinkedViewId）收集；exportElement＝由匯出回呼實際出現的連結元件反查。</summary>
        public string Via;
        public bool UidSynthetic;
        public long LinkInstanceId = -1;
        public string LinkInstanceUid, LinkName, DocTitle;
        /// <summary>Plan Region 所屬視圖（OwnerViewId）；link 來源指連結文件內的視圖。</summary>
        public long OwnerViewId = -1;
        public string OwnerViewName;
        /// <summary>PLAN_REGION_VIEW_RANGE 參數的額外探查（0.3.0）。</summary>
        public bool VrHasValue, VrReadOnly;
        public string VrDataType;
        /// <summary>實例上全部參數（名稱→值字串），供實機探查。</summary>
        public List<string[]> Params = new List<string[]>();
        /// <summary>0.5.0：主模型 Plan Region 不在視圖可見收集器內（類別或元件被隱藏，但仍影響剖切）。</summary>
        public bool HiddenInView;
    }

    /// <summary>0.3.0：主模型中的一個 RevitLinkInstance，以及它在此視圖的顯示設定與（連結視圖的）View Range。</summary>
    public sealed class LinkRec
    {
        public long Id;
        public string Uid, Name, TypeName, DocTitle;
        public bool Loaded;
        public Vec3 Origin, BasisX, BasisY, BasisZ;
        /// <summary>byHostView｜byLinkView｜custom｜none（此視圖沒有任何覆寫）｜unsupported（視圖不支援連結覆寫）｜error:…</summary>
        public string Visibility = "none";
        /// <summary>instance｜type｜none：GetLinkOverrides 是用實例還是連結類型 id 取到設定。</summary>
        public string OverridesFrom = "none";
        public long LinkedViewId = -1;
        public string LinkedViewName, LinkedViewType;
        /// <summary>host＝連結元件依主視圖的 View Range 切（viewRange 即主視圖的）；linkedView＝依連結視圖的 View Range（已轉主模型高度）；unknown＝custom 且沒有連結視圖。</summary>
        public string ViewRangeSource = "host";
        public ViewRangeRec ViewRange;
        /// <summary>在此視圖匯出的元件中，屬於這個連結的元件數。</summary>
        public int ElementCount;
        public string Note;
    }

    /// <summary>前景／背景填充圖樣（FillPatternElement 的 ElementId.Value，-1＝無）與顏色。</summary>
    public sealed class FillStyleRec
    {
        public long FgPattern = -1, BgPattern = -1;
        /// <summary>0.7.21：連結文件元件的圖樣 key（"L&lt;連結實例id&gt;:&lt;圖樣id&gt;"，同 export_cut_patterns 的 patternKey；對應 fillPatterns 的 key）；主文件元件為 null（key＝圖樣 id）。</summary>
        public string FgPatternKey, BgPatternKey;
        public string FgColor, BgColor;
        public bool Masking;
        public string Source;
        public bool IsEmpty =>FgPattern < 0 && BgPattern < 0 && FgColor == null && BgColor == null;
    }

    public sealed class MaterialFillRec
    {
        public long Id;
        public string Name;
        public FillStyleRec Cut = new FillStyleRec { Source = "materialCut" };
        public FillStyleRec Surface = new FillStyleRec { Source = "materialSurface" };
    }

    public sealed class FillGridRec
    {
        public double AngleDeg, OriginU, OriginV, Shift, Offset;
        public double[] Segments = new double[0];
    }

    public sealed class FillPatternRec
    {
        public long Id;
        /// <summary>0.7.21：圖樣所屬的連結實例 id；主文件＝-1。連結文件的圖樣 id 可能與主文件同號但定義不同，fillPatterns 的 key 因此改成 patternKey。</summary>
        public long LinkInstanceId = -1;
        public string Name;
        public string Target;   // Drafting／Model
        public bool IsSolid;
        public List<FillGridRec> Grids = new List<FillGridRec>();
    }

    public sealed class LineRec
    {
        public int Elem;           // ElementRec.Index；-1＝未歸屬元件
        public double[] Pts;       // u0,v0,u1,v1,...（至少 2 點）
        public double Width = -1;  // LineProperties.LineWidth 原值；-1＝無（例如 OnFaceEdge2D）
        public string Color;       // "#rrggbb" 或 null
        public long PatternId = -1;
        public int Transparency;
        public string Src;         // seg｜poly｜edge（見 docs/schema.md）
        public string Cls = "unknown";
        public string ClsBasis;
        /// <summary>推定的 Revit 線寬筆號（1–16）；-1＝不知道。API 沒有逐線筆號，只由 cls 與類別物件樣式推定。</summary>
        public int Pen = -1;
    }

    public sealed class FillRec
    {
        public int Elem;
        public double[] Pts;
        public string Color;
        public int Transparency;
        public string Src = "poly"; // poly＝OnPolylineSegments(IsFilled)；face＝OnFaceBegin 實驗路徑
        /// <summary>解析後的填充圖樣（由 FillResolver 依元件填充樣式推定；-1＝未知／純色）。</summary>
        public long FgPattern = -1, BgPattern = -1;
        /// <summary>0.7.21：同 FillStyleRec.FgPatternKey（連結文件的圖樣才有）。</summary>
        public string FgPatternKey, BgPatternKey;
        public string FgColor, BgColor;
        /// <summary>圖樣來源：elementOverride／filledRegionType／categoryOverride／materialCut／none。</summary>
        public string StyleSource = "none";
    }

    /// <summary>把元件的各種填充樣式來源依優先序解析成單一樣式（純邏輯，可單元測試）。</summary>
    public static class FillResolver
    {
        public static FillStyleRec Resolve(ElementRec e)
        {
            if (e == null) return null;
            if (e.FillOverride != null && !e.FillOverride.IsEmpty) return e.FillOverride;
            if (e.Fill != null && !e.Fill.IsEmpty) return e.Fill;
            if (e.CatFillOverride != null && !e.CatFillOverride.IsEmpty) return e.CatFillOverride;
            foreach (var m in e.Materials) if (m.Cut != null && !m.Cut.IsEmpty) return m.Cut;
            return null;
        }

        public static void Apply(DrawingData d)
        {
            foreach (var f in d.Fills)
            {
                if (f.Elem < 0 || f.Elem >= d.Elements.Count) continue;
                var s = Resolve(d.Elements[f.Elem]);
                if (s == null) continue;
                f.FgPattern = s.FgPattern; f.BgPattern = s.BgPattern; f.FgColor = s.FgColor; f.BgColor = s.BgColor;
                f.FgPatternKey = s.FgPatternKey; f.BgPatternKey = s.BgPatternKey;
                f.StyleSource = s.Source ?? "none";
            }
        }
    }

    public sealed class TextRec
    {
        public int Elem;
        public string Text;
        public double U, V;
        public double DirU, DirV;   // BaseDirection 投影
        public double UpU, UpV;     // UpDirection 投影
        public double Height, FontHeight, Width, WidthScale;
        public string Font, Color, HAlign, VAlign;
        public bool Bold, Italic, Underline;
    }

    public sealed class PatternRec
    {
        public long Id;
        public string Name;
        /// <summary>原始段落（type,length 交錯字串，例如 "dash:0.01"）供除錯。</summary>
        public List<string> RawSegments = new List<string>();
        /// <summary>on／off 交錯 dash array，單位同 Revit 回報的 Length（疑為紙面英呎，未驗證）；空＝實線。</summary>
        public double[] Dash = new double[0];
        public bool IsSolid;
    }

    public sealed class ExportStats
    {
        public int Elements, Polylines, Segments, Texts, Fills, FaceEdges, FaceSilhouettes, Errors;
        /// <summary>0.7.7：註記族群符號內、因實例變換帶比例而『不再套變換』的幾何點數（座標修正生效的證據；0＝這個視圖沒有此類符號）。</summary>
        public int AnnotationSymbolPoints;
        public long ElapsedMs;
        public double MaxOffPlane;
        public Dictionary<string, int> LinesByCategory = new Dictionary<string, int>();
        public Dictionary<string, int> LinesByClass = new Dictionary<string, int>();
        public Dictionary<string, int> Callbacks = new Dictionary<string, int>();
        public List<string> Warnings = new List<string>();
        public List<string> ErrorSamples = new List<string>();
    }

    public sealed class DrawingData
    {
        public ViewInfo View;
        public List<ElementRec> Elements = new List<ElementRec>();
        public List<LineRec> Lines = new List<LineRec>();
        public List<TextRec> Texts = new List<TextRec>();
        public List<FillRec> Fills = new List<FillRec>();
        public Dictionary<long, PatternRec> Patterns = new Dictionary<long, PatternRec>();
        /// <summary>0.7.21：key＝patternKey（主文件＝圖樣 id 字串；連結文件＝"L&lt;連結實例id&gt;:&lt;圖樣id&gt;"，見 CutPatternMath.PatternKey）。0.7.20 以前 key 是 long 圖樣 id，主檔與連結同 id 不同定義時後來的被先到的蓋掉。</summary>
        public Dictionary<string, FillPatternRec> FillPatterns = new Dictionary<string, FillPatternRec>();
        public List<PlanRegionRec> PlanRegions = new List<PlanRegionRec>();
        public List<LinkRec> Links = new List<LinkRec>();
        public ExportStats Stats = new ExportStats();
        public string Exporter = "RevitDrawingExport 0.7.21";
        public string RevitVersion;
        public string ExportedAtUtc;
    }

    /// <summary>以串流方式輸出 JSON（避免大視圖建立巨大字串）。座標四捨五入到 1e-5 英呎。</summary>
    public static class DrawingJsonWriter
    {
        public static void Write(DrawingData d, TextWriter tw)
        {
            using (var w = new JsonTextWriter(tw) { Formatting = Formatting.None, Culture = CultureInfo.InvariantCulture })
            {
                w.WriteStartObject();
                w.WritePropertyName("schema"); w.WriteValue(SchemaInfo.Name);
                w.WritePropertyName("version"); w.WriteValue(SchemaInfo.Version);
                w.WritePropertyName("exporter"); w.WriteValue(d.Exporter);
                w.WritePropertyName("revitVersion"); w.WriteValue(d.RevitVersion);
                w.WritePropertyName("exportedAtUtc"); w.WriteValue(d.ExportedAtUtc);
                w.WritePropertyName("units"); w.WriteValue("feet");
                w.WritePropertyName("lineWidthAssumedUnit"); w.WriteValue("paperFeet");
                w.WritePropertyName("mmPerFoot"); w.WriteValue(PaperMm.MmPerFoot);
                w.WritePropertyName("coordinateSystem");
                w.WriteValue("u=(p-origin).right, v=(p-origin).up, in view plane, feet, +v up; origin/right/up/viewDir are model-space (Revit internal feet)");

                // view
                var v = d.View;
                w.WritePropertyName("view"); w.WriteStartObject();
                Prop(w, "id", v.Id); Prop(w, "uniqueId", v.UniqueId); Prop(w, "name", v.Name);
                Prop(w, "viewType", v.ViewType); Prop(w, "scale", v.Scale);
                Prop(w, "displayStyle", v.DisplayStyle); Prop(w, "doc", v.DocTitle);
                PropVec(w, "origin", v.Origin); PropVec(w, "right", v.Right); PropVec(w, "up", v.Up); PropVec(w, "viewDir", v.ViewDir);
                Prop(w, "cropActive", v.CropActive);
                w.WritePropertyName("cropUv");
                if (v.CropUv == null) w.WriteNull();
                else { w.WriteStartArray(); foreach (var x in v.CropUv) WriteNum(w, x); w.WriteEndArray(); }
                if (v.SourceViewId >= 0) Prop(w, "sourceViewId", v.SourceViewId);
                if (v.PrimaryViewId >= 0) { Prop(w, "primaryViewId", v.PrimaryViewId); Prop(w, "primaryViewName", v.PrimaryViewName); }
                if (v.UnderlayBaseLevelId >= 0) { Prop(w, "underlayBaseLevelId", v.UnderlayBaseLevelId); Prop(w, "underlayBaseLevelName", v.UnderlayBaseLevelName); }
                if (v.UnderlayTopLevelId >= 0) { Prop(w, "underlayTopLevelId", v.UnderlayTopLevelId); Prop(w, "underlayTopLevelName", v.UnderlayTopLevelName); }
                // 0.7.7：註記族群符號（Grid Head、Tag 框、Generic Annotation）的線座標已修正（不再重複套實例變換）；舊版匯出檔沒有此欄位
                Prop(w, "annotationSymbolCoordFix", 1);
                Prop(w, "usedTempView", v.UsedTempView);
                if (v.RolledBack.HasValue) Prop(w, "rolledBack", v.RolledBack.Value);
                if (v.TempViewSelfSkipped > 0) Prop(w, "tempViewSelfSkipped", v.TempViewSelfSkipped);
                if (v.OverrideLog.Count > 0)
                {
                    w.WritePropertyName("overrideLog"); w.WriteStartArray();
                    foreach (var s in v.OverrideLog) w.WriteValue(s);
                    w.WriteEndArray();
                }
                if (v.SectionOverride != null)
                {
                    var so = v.SectionOverride;
                    w.WritePropertyName("sectionOverride"); w.WriteStartObject();
                    Prop(w, "mode", so.Mode); Prop(w, "viewFamilyTypeUsed", so.ViewFamilyTypeUsed); Prop(w, "typeFallback", so.TypeFallback);
                    Prop(w, "requested", so.RequestedJson);
                    if (so.RolledBack.HasValue) Prop(w, "rolledBack", so.RolledBack.Value);
                    Prop(w, "originMatches", so.OriginMatches); Prop(w, "viewDirMatches", so.ViewDirMatches); Prop(w, "farClipMatches", so.FarClipMatches);
                    w.WritePropertyName("originDeltaMm"); WriteNumN(w, so.OriginRequestedDeltaMm, 3);
                    w.WritePropertyName("viewDirDot"); WriteNumN(w, so.ViewDirDot, 6);
                    w.WritePropertyName("shiftAlongSourceViewDirFt"); WriteNumN(w, so.ShiftAlongSourceViewDirFt, 6);
                    w.WritePropertyName("farClipDepthFt"); WriteNumN(w, so.FarClipDepthFt, 6);
                    w.WritePropertyName("farClipDepthRequestedFt"); WriteNumN(w, so.FarClipDepthRequestedFt, 6);
                    Prop(w, "templateApplied", so.TemplateApplied != 0); Prop(w, "hiddenElementsCopied", so.HiddenElementsCopied);
                    Prop(w, "hiddenElementsScanned", so.HiddenElementsScanned); Prop(w, "hiddenScanTimedOut", so.HiddenScanTimedOut);
                    WriteSectionBox(w, "source", so.Source); WriteSectionBox(w, "applied", so.Applied);
                    w.WritePropertyName("notes"); w.WriteStartArray(); foreach (var n in so.Notes) w.WriteValue(n); w.WriteEndArray();
                    w.WriteEndObject();
                }
                if (v.ViewRange != null)
                {
                    var vr = v.ViewRange;
                    w.WritePropertyName("viewRange"); w.WriteStartObject();
                    Prop(w, "genLevelId", vr.GenLevelId); Prop(w, "genLevelName", vr.GenLevelName);
                    w.WritePropertyName("genLevelElevFt"); WriteNum(w, vr.GenLevelElevFt, 6);
                    foreach (var p in vr.Planes)
                    {
                        w.WritePropertyName(p.Name); w.WriteStartObject();
                        Prop(w, "mode", p.Mode);
                        if (p.LevelId >= 0) { Prop(w, "levelId", p.LevelId); Prop(w, "levelName", p.LevelName); w.WritePropertyName("levelElevFt"); WriteNum(w, p.LevelElevFt, 6); }
                        w.WritePropertyName("offsetFt"); WriteNum(w, p.OffsetFt, 6);
                        w.WritePropertyName("offsetMm"); WriteNum(w, p.OffsetFt * PaperMm.MmPerFoot, 2);
                        if (p.HasAbs) { w.WritePropertyName("absFt"); WriteNum(w, p.AbsFt, 6); w.WritePropertyName("absMm"); WriteNum(w, p.AbsFt * PaperMm.MmPerFoot, 2); }
                        w.WriteEndObject();
                    }
                    w.WriteEndObject();
                }
                if (v.ViewRangeOriginal != null) { w.WritePropertyName("viewRangeOriginal"); WriteViewRange(w, v.ViewRangeOriginal); }
                if (v.ViewRangeOverride != null)
                {
                    var vo = v.ViewRangeOverride;
                    w.WritePropertyName("viewRangeOverride"); w.WriteStartObject();
                    w.WritePropertyName("requestedOffsetFt"); w.WriteStartObject();
                    for (int pi = 0; pi < 4; pi++)
                        if (vo.RequestedOffsetFt[pi].HasValue) { w.WritePropertyName(ViewRangeOverrideMath.PlaneNames[pi]); WriteNum(w, vo.RequestedOffsetFt[pi].Value, 6); }
                    w.WriteEndObject();
                    Prop(w, "applied", vo.Applied);
                    w.WritePropertyName("viewRangeRestored"); if (vo.Restored.HasValue) w.WriteValue(vo.Restored.Value); else w.WriteNull();
                    Prop(w, "templateDetached", vo.TemplateDetached);
                    w.WritePropertyName("planRegions"); w.WriteStartObject();
                    Prop(w, "mode", vo.PlanRegionsMode);
                    w.WritePropertyName("removedIds"); w.WriteStartArray(); foreach (var rid in vo.RegionsRemoved) w.WriteValue(rid); w.WriteEndArray();
                    Prop(w, "removedCount", vo.RegionsRemoved.Count);
                    w.WritePropertyName("restored"); if (vo.RegionsRestored.HasValue) w.WriteValue(vo.RegionsRestored.Value); else w.WriteNull();
                    w.WriteEndObject();
                    w.WritePropertyName("notes"); w.WriteStartArray(); foreach (var n in vo.Notes) w.WriteValue(n); w.WriteEndArray();
                    w.WriteEndObject();
                }
                if (v.Section != null) WriteSectionBox(w, "sectionBox", v.Section);
                w.WriteEndObject();

                // patterns
                w.WritePropertyName("linePatterns"); w.WriteStartObject();
                foreach (var kv in d.Patterns)
                {
                    w.WritePropertyName(kv.Key.ToString(CultureInfo.InvariantCulture));
                    w.WriteStartObject();
                    Prop(w, "name", kv.Value.Name);
                    Prop(w, "solid", kv.Value.IsSolid);
                    w.WritePropertyName("dash"); w.WriteStartArray(); foreach (var x in kv.Value.Dash) WriteNum(w, x, 7); w.WriteEndArray();
                    w.WritePropertyName("dashMm"); w.WriteStartArray(); foreach (var x in kv.Value.Dash) WriteNum(w, PaperMm.ToMm(x), 4); w.WriteEndArray();
                    w.WritePropertyName("raw"); w.WriteStartArray(); foreach (var s in kv.Value.RawSegments) w.WriteValue(s); w.WriteEndArray();
                    w.WriteEndObject();
                }
                w.WriteEndObject();

                // fill patterns
                w.WritePropertyName("fillPatterns"); w.WriteStartObject();
                foreach (var kv in d.FillPatterns)
                {
                    var fp = kv.Value;
                    w.WritePropertyName(kv.Key);
                    w.WriteStartObject();
                    Prop(w, "name", fp.Name); Prop(w, "target", fp.Target); Prop(w, "solid", fp.IsSolid);
                    if (fp.LinkInstanceId >= 0) { Prop(w, "linkInstanceId", fp.LinkInstanceId); Prop(w, "patternId", fp.Id); }
                    w.WritePropertyName("grids"); w.WriteStartArray();
                    foreach (var g in fp.Grids)
                    {
                        w.WriteStartObject();
                        w.WritePropertyName("angleDeg"); WriteNum(w, g.AngleDeg, 4);
                        w.WritePropertyName("origin"); w.WriteStartArray(); WriteNum(w, g.OriginU, 6); WriteNum(w, g.OriginV, 6); w.WriteEndArray();
                        w.WritePropertyName("shift"); WriteNum(w, g.Shift, 6);
                        w.WritePropertyName("offset"); WriteNum(w, g.Offset, 6);
                        w.WritePropertyName("segments"); w.WriteStartArray(); foreach (var s in g.Segments) WriteNum(w, s, 6); w.WriteEndArray();
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();
                    w.WriteEndObject();
                }
                w.WriteEndObject();

                // elements
                w.WritePropertyName("elements"); w.WriteStartArray();
                foreach (var e in d.Elements)
                {
                    w.WriteStartObject();
                    Prop(w, "i", e.Index); Prop(w, "id", e.Id); Prop(w, "uid", e.Uid);
                    if (e.UidSynthetic) Prop(w, "uidSynthetic", true);
                    Prop(w, "docTitle", e.DocTitle);
                    if (e.OwnerViewId >= 0)
                    {
                        w.WritePropertyName("ownerView"); w.WriteStartObject();
                        Prop(w, "id", e.OwnerViewId); Prop(w, "name", e.OwnerViewName); Prop(w, "viewType", e.OwnerViewType);
                        w.WriteEndObject();
                    }
                    Prop(w, "cat", e.Cat); Prop(w, "bic", e.Bic); Prop(w, "fam", e.Family); Prop(w, "type", e.Type);
                    if (e.IsAnnotation) Prop(w, "anno", true);
                    if (e.CatCutPen >= 0) Prop(w, "cutPen", e.CatCutPen);
                    if (e.CatProjPen >= 0) Prop(w, "projPen", e.CatProjPen);
                    if (e.Halftone) Prop(w, "halftone", true);
                    WriteFillStyle(w, "fill", e.Fill);
                    WriteFillStyle(w, "fillOverride", e.FillOverride);
                    WriteFillStyle(w, "categoryFillOverride", e.CatFillOverride);
                    if (e.Materials.Count > 0)
                    {
                        w.WritePropertyName("materials"); w.WriteStartArray();
                        foreach (var m in e.Materials)
                        {
                            w.WriteStartObject();
                            Prop(w, "id", m.Id); Prop(w, "name", m.Name);
                            WriteFillStyle(w, "cut", m.Cut);
                            WriteFillStyle(w, "surface", m.Surface);
                            w.WriteEndObject();
                        }
                        w.WriteEndArray();
                    }
                    if (e.LinkInstanceId >= 0)
                    {
                        w.WritePropertyName("link"); w.WriteStartObject();
                        Prop(w, "id", e.LinkInstanceId); Prop(w, "uid", e.LinkInstanceUid); Prop(w, "name", e.LinkName);
                        w.WriteEndObject();
                    }
                    if (e.Bbox3d != null)
                    {
                        w.WritePropertyName("bbox3d"); w.WriteStartArray();
                        foreach (var bv in e.Bbox3d) WriteNum(w, bv);
                        w.WriteEndArray();
                    }
                    if (e.Canopy != null) { w.WritePropertyName("canopy"); e.Canopy.ToJObject().WriteTo(w); }
                    if (e.LevelId >= 0)
                    {
                        Prop(w, "levelId", e.LevelId); Prop(w, "levelName", e.LevelName);
                        if (e.LevelElevFt.HasValue) PropD(w, "levelElevFt", e.LevelElevFt.Value);
                    }
                    if (e.BaseOffsetFt.HasValue) PropD(w, "baseOffset", e.BaseOffsetFt.Value);
                    if (e.WallTopLevelName != null) { Prop(w, "wallTopLevelName", e.WallTopLevelName); if (e.WallTopLevelElevFt.HasValue) PropD(w, "wallTopLevelElevFt", e.WallTopLevelElevFt.Value); }
                    if (e.WallTopOffsetFt.HasValue) PropD(w, "wallTopOffset", e.WallTopOffsetFt.Value);
                    if (e.WallHeightFt.HasValue) PropD(w, "wallHeight", e.WallHeightFt.Value);
                    if (e.Xform != null)
                    {
                        var x = e.Xform;
                        w.WritePropertyName("transform"); w.WriteStartObject();
                        PropVec(w, "origin", x.Origin); PropVec(w, "basisX", x.BasisX); PropVec(w, "basisY", x.BasisY); PropVec(w, "basisZ", x.BasisZ);
                        Prop(w, "facingFlipped", x.FacingFlipped); Prop(w, "handFlipped", x.HandFlipped); Prop(w, "mirrored", x.Mirrored);
                        Prop(w, "typeId", x.TypeId); Prop(w, "typeUniqueId", x.TypeUniqueId);
                        Prop(w, "familyName", x.FamilyName); Prop(w, "typeName", x.TypeName);
                        Prop(w, "hostId", x.HostId);
                        w.WriteEndObject();
                    }
                    w.WriteEndObject();
                }
                w.WriteEndArray();

                // plan regions
                w.WritePropertyName("planRegions"); w.WriteStartArray();
                foreach (var pr in d.PlanRegions) WritePlanRegion(w, pr);
                w.WriteEndArray();

                // links（0.3.0）
                w.WritePropertyName("links"); w.WriteStartArray();
                foreach (var lk in d.Links) WriteLink(w, lk);
                w.WriteEndArray();

                // lines
                w.WritePropertyName("lines"); w.WriteStartArray();
                foreach (var l in d.Lines)
                {
                    w.WriteStartObject();
                    Prop(w, "e", l.Elem);
                    w.WritePropertyName("p"); w.WriteStartArray(); foreach (var x in l.Pts) WriteNum(w, x); w.WriteEndArray();
                    if (l.Width >= 0)
                    {
                        w.WritePropertyName("w"); WriteNum(w, l.Width, 7);
                        w.WritePropertyName("wmm"); WriteNum(w, PaperMm.ToMm(l.Width), 4);
                    }
                    if (l.Pen >= 0) Prop(w, "pen", l.Pen);
                    if (l.Elem >= 0 && d.Elements[l.Elem].Halftone) Prop(w, "ht", true);
                    if (l.Color != null) Prop(w, "c", l.Color);
                    if (l.PatternId >= 0) Prop(w, "pat", l.PatternId);
                    if (l.Transparency != 0) Prop(w, "t", l.Transparency);
                    Prop(w, "src", l.Src);
                    Prop(w, "cls", l.Cls);
                    w.WriteEndObject();
                }
                w.WriteEndArray();

                // fills
                w.WritePropertyName("fills"); w.WriteStartArray();
                foreach (var f in d.Fills)
                {
                    w.WriteStartObject();
                    Prop(w, "e", f.Elem);
                    w.WritePropertyName("p"); w.WriteStartArray(); foreach (var x in f.Pts) WriteNum(w, x); w.WriteEndArray();
                    if (f.Color != null) Prop(w, "c", f.Color);
                    if (f.Transparency != 0) Prop(w, "t", f.Transparency);
                    Prop(w, "src", f.Src);
                    if (f.FgPattern >= 0) Prop(w, "fgPattern", f.FgPattern);
                    if (f.FgPatternKey != null) Prop(w, "fgPatternKey", f.FgPatternKey);
                    if (f.FgColor != null) Prop(w, "fgColor", f.FgColor);
                    if (f.BgPattern >= 0) Prop(w, "bgPattern", f.BgPattern);
                    if (f.BgPatternKey != null) Prop(w, "bgPatternKey", f.BgPatternKey);
                    if (f.BgColor != null) Prop(w, "bgColor", f.BgColor);
                    Prop(w, "styleSource", f.StyleSource);
                    w.WriteEndObject();
                }
                w.WriteEndArray();

                // texts
                w.WritePropertyName("texts"); w.WriteStartArray();
                foreach (var t in d.Texts)
                {
                    w.WriteStartObject();
                    Prop(w, "e", t.Elem); Prop(w, "s", t.Text);
                    w.WritePropertyName("p"); w.WriteStartArray(); WriteNum(w, t.U); WriteNum(w, t.V); w.WriteEndArray();
                    w.WritePropertyName("dir"); w.WriteStartArray(); WriteNum(w, t.DirU, 6); WriteNum(w, t.DirV, 6); w.WriteEndArray();
                    w.WritePropertyName("up"); w.WriteStartArray(); WriteNum(w, t.UpU, 6); WriteNum(w, t.UpV, 6); w.WriteEndArray();
                    w.WritePropertyName("h"); WriteNum(w, t.Height, 6);
                    w.WritePropertyName("fh"); WriteNum(w, t.FontHeight, 6);
                    w.WritePropertyName("wd"); WriteNum(w, t.Width, 6);
                    w.WritePropertyName("ws"); WriteNum(w, t.WidthScale, 6);
                    Prop(w, "font", t.Font); if (t.Color != null) Prop(w, "c", t.Color);
                    Prop(w, "ha", t.HAlign); Prop(w, "va", t.VAlign);
                    if (t.Bold) Prop(w, "b", true); if (t.Italic) Prop(w, "i", true); if (t.Underline) Prop(w, "u", true);
                    Prop(w, "cls", "annotation");
                    w.WriteEndObject();
                }
                w.WriteEndArray();

                // stats
                var s2 = d.Stats;
                w.WritePropertyName("stats"); w.WriteStartObject();
                Prop(w, "elements", s2.Elements); Prop(w, "polylines", s2.Polylines); Prop(w, "segments", s2.Segments);
                Prop(w, "texts", s2.Texts); Prop(w, "fills", s2.Fills);
                Prop(w, "faceEdges", s2.FaceEdges); Prop(w, "faceSilhouettesSkipped", s2.FaceSilhouettes);
                Prop(w, "errors", s2.Errors); Prop(w, "elapsedMs", s2.ElapsedMs);
                Prop(w, "annotationSymbolPoints", s2.AnnotationSymbolPoints);
                w.WritePropertyName("depthSpanFeet"); WriteNum(w, s2.MaxOffPlane, 6);
                PropDict(w, "linesByCategory", s2.LinesByCategory);
                PropDict(w, "linesByClass", s2.LinesByClass);
                PropDict(w, "callbacks", s2.Callbacks);
                w.WritePropertyName("warnings"); w.WriteStartArray(); foreach (var x in s2.Warnings) w.WriteValue(x); w.WriteEndArray();
                w.WritePropertyName("errorSamples"); w.WriteStartArray(); foreach (var x in s2.ErrorSamples) w.WriteValue(x); w.WriteEndArray();
                w.WriteEndObject();

                w.WriteEndObject();
            }
        }

        public static string ToJson(DrawingData d)
        {
            var sb = new StringBuilder();
            using (var sw = new StringWriter(sb, CultureInfo.InvariantCulture)) Write(d, sw);
            return sb.ToString();
        }

        private static void WritePlanRegion(JsonWriter w, PlanRegionRec pr)
        {
            w.WriteStartObject();
            Prop(w, "id", pr.Id); Prop(w, "uid", pr.Uid); Prop(w, "name", pr.Name);
            Prop(w, "source", pr.Source); Prop(w, "docTitle", pr.DocTitle);
            if (pr.UidSynthetic) Prop(w, "uidSynthetic", true);
            if (pr.Via != null) Prop(w, "via", pr.Via);
            if (pr.LinkInstanceId >= 0) { Prop(w, "linkInstanceId", pr.LinkInstanceId); Prop(w, "linkInstanceUid", pr.LinkInstanceUid); Prop(w, "linkName", pr.LinkName); }
            if (pr.OwnerViewId >= 0) { Prop(w, "ownerViewId", pr.OwnerViewId); Prop(w, "ownerViewName", pr.OwnerViewName); }
            if (pr.HiddenInView) Prop(w, "hiddenInView", true);
            Prop(w, "boundarySource", pr.BoundarySource);
            if (pr.BoundaryApprox) Prop(w, "boundaryApprox", true);
            if (!double.IsNaN(pr.SketchZ)) { w.WritePropertyName("sketchZFt"); WriteNum(w, pr.SketchZ, 6); }
            w.WritePropertyName("loops"); w.WriteStartArray();
            foreach (var l in pr.Loops) { w.WriteStartArray(); foreach (var x in l) WriteNum(w, x); w.WriteEndArray(); }
            w.WriteEndArray();
            w.WritePropertyName("loopsUv"); w.WriteStartArray();
            foreach (var l in pr.LoopsUv) { w.WriteStartArray(); foreach (var x in l) WriteNum(w, x); w.WriteEndArray(); }
            w.WriteEndArray();
            w.WritePropertyName("viewRangeRaw"); w.WriteStartObject();
            Prop(w, "storage", pr.VrStorage); Prop(w, "asString", pr.VrString); Prop(w, "asValueString", pr.VrValueString);
            if (pr.VrElementId >= 0) Prop(w, "asElementId", pr.VrElementId);
            if (pr.VrInteger != int.MinValue) Prop(w, "asInteger", pr.VrInteger);
            Prop(w, "hasValue", pr.VrHasValue); Prop(w, "readOnly", pr.VrReadOnly); Prop(w, "dataType", pr.VrDataType);
            w.WriteEndObject();
            w.WritePropertyName("viewRange");
            if (pr.ViewRange == null) w.WriteNull(); else WriteViewRange(w, pr.ViewRange);
            Prop(w, "viewRangeNote", pr.ViewRangeNote);
            if (pr.ViewRangeProbed != null)
            {
                w.WritePropertyName("viewRangeProbed");
                Newtonsoft.Json.Linq.JToken.FromObject(pr.ViewRangeProbed).WriteTo(w);
            }
            w.WritePropertyName("params"); w.WriteStartArray();
            foreach (var kv in pr.Params) { w.WriteStartArray(); w.WriteValue(kv[0]); w.WriteValue(kv[1]); w.WriteEndArray(); }
            w.WriteEndArray();
            w.WriteEndObject();
        }

        private static void WriteViewRange(JsonWriter w, ViewRangeRec vr)
        {
            w.WriteStartObject();
            Prop(w, "genLevelId", vr.GenLevelId); Prop(w, "genLevelName", vr.GenLevelName);
            w.WritePropertyName("genLevelElevFt"); WriteNum(w, vr.GenLevelElevFt, 6);
            foreach (var p in vr.Planes)
            {
                w.WritePropertyName(p.Name); w.WriteStartObject();
                Prop(w, "mode", p.Mode);
                if (p.LevelId >= 0) { Prop(w, "levelId", p.LevelId); Prop(w, "levelName", p.LevelName); w.WritePropertyName("levelElevFt"); WriteNum(w, p.LevelElevFt, 6); }
                w.WritePropertyName("offsetFt"); WriteNum(w, p.OffsetFt, 6);
                w.WritePropertyName("offsetMm"); WriteNum(w, p.OffsetFt * PaperMm.MmPerFoot, 2);
                if (p.HasAbs) { w.WritePropertyName("absFt"); WriteNum(w, p.AbsFt, 6); w.WritePropertyName("absMm"); WriteNum(w, p.AbsFt * PaperMm.MmPerFoot, 2); }
                if (p.HasHostAbs) { w.WritePropertyName("hostAbsFt"); WriteNum(w, p.HostAbsFt, 6); w.WritePropertyName("hostAbsMm"); WriteNum(w, p.HostAbsFt * PaperMm.MmPerFoot, 2); }
                w.WriteEndObject();
            }
            w.WriteEndObject();
        }

        private static void WriteLink(JsonWriter w, LinkRec lk)
        {
            w.WriteStartObject();
            Prop(w, "id", lk.Id); Prop(w, "uid", lk.Uid); Prop(w, "name", lk.Name); Prop(w, "typeName", lk.TypeName);
            Prop(w, "docTitle", lk.DocTitle); Prop(w, "loaded", lk.Loaded);
            w.WritePropertyName("transform"); w.WriteStartObject();
            PropVec(w, "origin", lk.Origin); PropVec(w, "basisX", lk.BasisX); PropVec(w, "basisY", lk.BasisY); PropVec(w, "basisZ", lk.BasisZ);
            w.WriteEndObject();
            Prop(w, "visibility", lk.Visibility); Prop(w, "overridesFrom", lk.OverridesFrom);
            if (lk.LinkedViewId >= 0) { Prop(w, "linkedViewId", lk.LinkedViewId); Prop(w, "linkedViewName", lk.LinkedViewName); Prop(w, "linkedViewType", lk.LinkedViewType); }
            Prop(w, "viewRangeSource", lk.ViewRangeSource);
            w.WritePropertyName("viewRange");
            if (lk.ViewRange == null) w.WriteNull(); else WriteViewRange(w, lk.ViewRange);
            Prop(w, "elementCount", lk.ElementCount);
            Prop(w, "note", lk.Note);
            w.WriteEndObject();
        }

        private static void WriteFillStyle(JsonWriter w, string name, FillStyleRec f)
        {
            if (f == null || f.IsEmpty) return;
            w.WritePropertyName(name); w.WriteStartObject();
            if (f.FgPattern >= 0) Prop(w, "fgPattern", f.FgPattern);
            if (f.FgPatternKey != null) Prop(w, "fgPatternKey", f.FgPatternKey);
            if (f.FgColor != null) Prop(w, "fgColor", f.FgColor);
            if (f.BgPattern >= 0) Prop(w, "bgPattern", f.BgPattern);
            if (f.BgPatternKey != null) Prop(w, "bgPatternKey", f.BgPatternKey);
            if (f.BgColor != null) Prop(w, "bgColor", f.BgColor);
            if (f.Masking) Prop(w, "masking", true);
            Prop(w, "source", f.Source);
            w.WriteEndObject();
        }

        private static void WriteNum(JsonWriter w, double x, int digits = 5)
        {
            if (double.IsNaN(x) || double.IsInfinity(x)) { w.WriteValue(0); return; }
            w.WriteValue(Math.Round(x, digits));
        }
        private static void WriteNumN(JsonWriter w, double x, int digits = 5)
        {
            if (double.IsNaN(x) || double.IsInfinity(x)) { w.WriteNull(); return; }
            w.WriteValue(Math.Round(x, digits));
        }
        private static void WriteSectionBox(JsonWriter w, string name, SectionBoxRec s)
        {
            w.WritePropertyName(name);
            if (s == null) { w.WriteNull(); return; }
            w.WriteStartObject();
            PropVec(w, "origin", s.Origin); PropVec(w, "right", s.Right); PropVec(w, "up", s.Up); PropVec(w, "viewDir", s.ViewDir);
            w.WritePropertyName("min"); w.WriteStartArray(); WriteNum(w, s.MinX, 6); WriteNum(w, s.MinY, 6); WriteNum(w, s.MinZ, 6); w.WriteEndArray();
            w.WritePropertyName("max"); w.WriteStartArray(); WriteNum(w, s.MaxX, 6); WriteNum(w, s.MaxY, 6); WriteNum(w, s.MaxZ, 6); w.WriteEndArray();
            Prop(w, "farClipMode", s.FarClipMode);
            if (s.HasFarClip) { w.WritePropertyName("farClipOffsetFt"); WriteNum(w, s.FarClipOffsetFt, 6); }
            w.WriteEndObject();
        }
        private static void Prop(JsonWriter w, string n, string v) { w.WritePropertyName(n); if (v == null) w.WriteNull(); else w.WriteValue(v); }
        private static void Prop(JsonWriter w, string n, long v) { w.WritePropertyName(n); w.WriteValue(v); }
        private static void Prop(JsonWriter w, string n, int v) { w.WritePropertyName(n); w.WriteValue(v); }
        private static void Prop(JsonWriter w, string n, bool v) { w.WritePropertyName(n); w.WriteValue(v); }
        private static void PropD(JsonWriter w, string n, double v) { w.WritePropertyName(n); WriteNum(w, v); }
        private static void PropVec(JsonWriter w, string n, Vec3 v)
        {
            w.WritePropertyName(n); w.WriteStartArray(); WriteNum(w, v.X, 6); WriteNum(w, v.Y, 6); WriteNum(w, v.Z, 6); w.WriteEndArray();
        }
        private static void PropDict(JsonWriter w, string n, Dictionary<string, int> d)
        {
            w.WritePropertyName(n); w.WriteStartObject();
            foreach (var kv in d) { w.WritePropertyName(kv.Key); w.WriteValue(kv.Value); }
            w.WriteEndObject();
        }
    }

    /// <summary>
    /// 線類別推定：cut（切面線）／projection（投影線）／symbol（族群平面符號）／annotation（註記）／unknown。
    /// IExportContext2D 的回呼沒有直接提供 cut／projection 旗標，這裡用可得的間接證據推定：
    ///   annotation：註記類別元件、視圖專屬元素（OwnerViewId 有效）、所有 OnText；信心高。
    ///   cut／projection：同一類別在本視圖出現 ≥2 種線寬、且類別物件樣式的切面筆號 &gt; 投影筆號時，
    ///     最大線寬者判 cut、其餘判 projection（ClsBasis=widthRank）；信心中。
    ///   symbol：目前沒有可靠證據，一律不判（見 docs/schema.md「線類別」）。
    ///   其餘 unknown。
    /// </summary>
    public static class LineClassifier
    {
        public static void Run(DrawingData d)
        {
            // 每類別的相異線寬
            var widthsByCat = new Dictionary<string, SortedSet<double>>();
            foreach (var l in d.Lines)
            {
                if (l.Elem < 0 || l.Width < 0) continue;
                var e = d.Elements[l.Elem];
                if (e.IsAnnotation) continue;
                SortedSet<double> set;
                if (!widthsByCat.TryGetValue(e.Cat ?? "", out set)) widthsByCat[e.Cat ?? ""] = set = new SortedSet<double>();
                set.Add(Math.Round(l.Width, 7));
            }
            foreach (var l in d.Lines)
            {
                if (l.Elem < 0) { l.Cls = "unknown"; l.ClsBasis = "noElement"; continue; }
                var e = d.Elements[l.Elem];
                if (e.IsAnnotation) { l.Cls = "annotation"; l.ClsBasis = "annotationCategory"; continue; }
                Classify(l, e, widthsByCat);
            }
            // 筆號：API 沒有逐線筆號；cut→類別切面筆號，projection／annotation→類別投影筆號，
            // 切與投影筆號相同時 unknown 也可確定；其餘 -1。
            foreach (var l in d.Lines)
            {
                l.Pen = -1;
                if (l.Elem < 0) continue;
                var e = d.Elements[l.Elem];
                if (l.Cls == "cut") l.Pen = e.CatCutPen;
                else if (l.Cls == "projection" || l.Cls == "annotation") l.Pen = e.CatProjPen;
                else if (e.CatCutPen >= 0 && e.CatCutPen == e.CatProjPen) l.Pen = e.CatCutPen;
            }
            var counts = d.Stats.LinesByClass;
            counts.Clear();
            foreach (var l in d.Lines)
            {
                int c; counts.TryGetValue(l.Cls, out c); counts[l.Cls] = c + 1;
            }
            int tc = d.Texts.Count;
            if (tc > 0) { int c; counts.TryGetValue("annotation", out c); counts["annotation"] = c + tc; }
        }

        private static void Classify(LineRec l, ElementRec e, Dictionary<string, SortedSet<double>> widthsByCat)
        {
            l.Cls = "unknown";
            if (l.Width < 0) { l.ClsBasis = "noWidth"; return; }
            SortedSet<double> set;
            if (!widthsByCat.TryGetValue(e.Cat ?? "", out set) || set.Count < 2) { l.ClsBasis = "singleWidth"; return; }
            if (e.CatCutPen < 0 || e.CatProjPen < 0) { l.ClsBasis = "noCategoryPens"; return; }
            if (e.CatCutPen <= e.CatProjPen) { l.ClsBasis = "cutNotHeavier"; return; }
            double w = Math.Round(l.Width, 7);
            l.Cls = (w >= set.Max - 1e-9) ? "cut" : "projection";
            l.ClsBasis = "widthRank";
        }
    }
}
