using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Newtonsoft.Json.Linq;
using RevitDrawingExport.Core;
using RevitDrawingExport.Server;

namespace RevitDrawingExport.Export
{
    public sealed class LineWeightProbeOptions
    {
        public List<int> Pens = LineWeightMath.NormalizePens(null);
        public List<int> Scales = new List<int>();
        /// <summary>auto＝先 drafting、沒線再 plan；drafting／plan＝只用該種。</summary>
        public string Kind = "auto";
        /// <summary>每條探針線的長度（英呎）。</summary>
        public double LineLenFt = 3.0;
    }

    /// <summary>
    /// 0.7.6：線寬校準。Revit 沒有 API 可讀線寬表，所以在 TransactionGroup 內建暫存視圖（先 drafting，不行就 plan＋小裁剪框），
    /// 對 1–16 號筆各畫一條詳圖線（元件層級覆寫 ProjectionLineWeight＝該筆號），逐一切換視圖比例後以 CustomExporter 匯出，
    /// 讀每條線的 LineProperties.LineWidth；結束一定 RollBack，並比對模型元件數。
    /// 結果直接回答「wmm 是否等於線寬表在該視圖比例下的厚度」：把匯出檔的 wmm 值拿來比對 table（tools/check_line_widths.py）。
    /// </summary>
    public static class LineWeightProbe
    {
        public static JObject Run(Document doc, View source, LineWeightProbeOptions o)
        {
            var log = new List<string>(); var warnings = new List<string>();
            string error = null, kindUsed = null;
            int before = Count(doc);
            bool rolledBack = false;
            var samples = new List<WeightSample>();
            var perKind = new JArray();
            using (var tg = new TransactionGroup(doc, "RevitDrawingExport 線寬校準"))
            {
                tg.Start();
                try
                {
                    var kinds = o.Kind == "drafting" ? new[] { "drafting" } : o.Kind == "plan" ? new[] { "plan" } : new[] { "drafting", "plan" };
                    foreach (var kind in kinds)
                    {
                        var kindSamples = new List<WeightSample>();
                        string kerr = null;
                        try { RunKind(doc, kind, o, kindSamples, log); }
                        catch (Exception ex) { kerr = ex.GetType().Name + ": " + ex.Message; log.Add(kind + " 失敗：" + kerr); }
                        int measured = kindSamples.Count(s => s.WidthFt >= 0);
                        perKind.Add(new JObject { ["kind"] = kind, ["measured"] = measured, ["total"] = kindSamples.Count, ["error"] = kerr });
                        if (measured > 0) { samples = kindSamples; kindUsed = kind; break; }
                    }
                    if (kindUsed == null) error = "兩種暫存視圖都沒量到任何線寬（見 log、kinds）";
                }
                catch (Exception ex) { error = ex.GetType().Name + ": " + ex.Message; Log.Error("probe_line_weights", ex); }
                finally
                {
                    for (int attempt = 1; attempt <= 2 && !rolledBack; attempt++)
                    {
                        try { tg.RollBack(); rolledBack = true; if (attempt > 1) warnings.Add("RollBack 第 " + attempt + " 次才成功"); }
                        catch (Exception ex)
                        {
                            Log.Error("線寬校準 RollBack 失敗（第 " + attempt + " 次）", ex);
                            warnings.Add("RollBack 失敗（第 " + attempt + " 次）：" + ex.Message);
                            if (attempt == 1) { try { System.Threading.Thread.Sleep(200); } catch { } }
                        }
                    }
                }
            }
            int after = Count(doc);
            bool unchanged = before == after;
            bool clean = rolledBack && unchanged;
            bool ok = clean && kindUsed != null;
            if (kindUsed != null && !clean) error = null;   // 量到了但沒復原乾淨：下面補上復原錯誤
            if (!rolledBack) error = (error != null ? error + "；" : "") + "RollBack 失敗（已重試一次），文件可能殘留暫存視圖與詳圖線，請關閉不存檔";
            else if (!unchanged) error = (error != null ? error + "；" : "") + "模型元件數改變（before=" + before + "，after=" + after + "），暫存物件可能殘留";

            var table = LineWeightMath.BuildTableMm(samples);
            var analysis = LineWeightMath.Analyze(samples);
            var tj = new JObject();
            foreach (var pen in table)
            {
                var row = new JObject();
                foreach (var sc in pen.Value) row[sc.Key.ToString()] = Math.Round(sc.Value, 5);
                tj[pen.Key.ToString()] = row;
            }
            var res = new JObject
            {
                ["ok"] = ok,
                ["error"] = error,
                ["rolledBack"] = rolledBack, ["clean"] = clean,
                ["modelElementCount"] = new JObject { ["before"] = before, ["after"] = after, ["unchanged"] = unchanged },
                ["kind"] = kindUsed,
                ["kinds"] = perKind,
                ["scales"] = new JArray(o.Scales.Select(x => (object)x).ToArray()),
                ["pens"] = new JArray(o.Pens.Select(x => (object)x).ToArray()),
                ["sourceView"] = source != null ? new JObject { ["id"] = source.Id.Value, ["name"] = source.Name, ["scale"] = SafeScale(source) } : null,
                ["unitsNote"] = "widthFt＝CustomExporter 回報的 LineProperties.LineWidth（英呎）；tableMm＝widthFt×304.8，與匯出檔的 wmm 同一換算",
                ["tableMm"] = tj,
                ["analysis"] = new JObject
                {
                    ["scaleDependent"] = analysis.ScaleDependent,
                    ["dependentPens"] = new JArray(analysis.DependentPens.Select(x => (object)x).ToArray()),
                    ["monotonicInPen"] = analysis.MonotonicInPen,
                    ["measured"] = analysis.Measured, ["total"] = analysis.Total,
                },
                ["samples"] = new JArray(samples.Select(s => (object)new JObject
                {
                    ["pen"] = s.Pen, ["scale"] = s.Scale,
                    ["widthFt"] = s.WidthFt >= 0 ? (JToken)Math.Round(s.WidthFt, 9) : JValue.CreateNull(),
                    ["wmm"] = s.WidthFt >= 0 ? (JToken)Math.Round(LineWeightMath.ToMm(s.WidthFt), 5) : JValue.CreateNull(),
                }).ToArray()),
                ["log"] = new JArray(log.Select(x => (object)x).ToArray()),
                ["warnings"] = new JArray(warnings.Select(x => (object)x).ToArray()),
            };
            return res;
        }

        private static void RunKind(Document doc, string kind, LineWeightProbeOptions o, List<WeightSample> outSamples, List<string> log)
        {
            View view;
            var penByElem = new Dictionary<long, int>();
            using (var t = new Transaction(doc, "RevitDrawingExport 線寬校準：建視圖與探針線"))
            {
                t.Start();
                if (kind == "drafting")
                {
                    var vft = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().FirstOrDefault(v => v.ViewFamily == ViewFamily.Drafting);
                    if (vft == null) throw new InvalidOperationException("文件沒有 Drafting 視圖類型");
                    view = ViewDrafting.Create(doc, vft.Id);
                }
                else
                {
                    var vft = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().FirstOrDefault(v => v.ViewFamily == ViewFamily.FloorPlan);
                    var lvl = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(l => l.Elevation).FirstOrDefault();
                    if (vft == null || lvl == null) throw new InvalidOperationException("文件沒有 FloorPlan 視圖類型或樓層");
                    view = ViewPlan.Create(doc, vft.Id, lvl.Id);
                }
                try { if (view.ViewTemplateId != null && view.ViewTemplateId.Value > 0) { view.ViewTemplateId = ElementId.InvalidElementId; log.Add(kind + "：脫離視圖樣板"); } } catch (Exception ex) { log.Add(kind + "：脫離樣板失敗 " + ex.Message); }
                try { view.DetailLevel = ViewDetailLevel.Fine; } catch { }
                double gap = 0.5;
                for (int i = 0; i < o.Pens.Count; i++)
                {
                    double y = i * gap;
                    var line = Line.CreateBound(new XYZ(0, y, 0), new XYZ(o.LineLenFt, y, 0));
                    var dc = doc.Create.NewDetailCurve(view, line);
                    var ogs = new OverrideGraphicSettings();
                    ogs.SetProjectionLineWeight(o.Pens[i]);
                    view.SetElementOverrides(dc.Id, ogs);
                    penByElem[dc.Id.Value] = o.Pens[i];
                }
                if (kind == "plan")
                {
                    // 平面視圖會帶出整個模型：把裁剪框縮到探針線附近，其他元件被裁掉
                    try
                    {
                        view.CropBoxActive = true;
                        var cb = view.CropBox;
                        cb.Min = new XYZ(-1, -1, cb.Min.Z); cb.Max = new XYZ(o.LineLenFt + 1, o.Pens.Count * gap + 1, cb.Max.Z);
                        view.CropBox = cb;
                    }
                    catch (Exception ex) { log.Add("plan：設定裁剪框失敗 " + ex.Message); }
                }
                doc.Regenerate();
                t.Commit();
            }
            log.Add(kind + "：建立視圖 " + view.Id.Value + "、探針線 " + penByElem.Count + " 條");

            var opt = new ExportOptionsEx { IncludeAnnotations = true, IncludeGeometricObjects = true, IncludePatternLines = false };
            foreach (var sc in o.Scales)
            {
                using (var t = new Transaction(doc, "RevitDrawingExport 線寬校準：切換比例"))
                {
                    t.Start();
                    view.Scale = sc;
                    doc.Regenerate();
                    t.Commit();
                }
                var data = ViewExporter.ExportData(doc, view, opt);
                // 元件 index → id；每條探針線可能有多個 LineRec（取最大線寬）
                var widthByElemId = new Dictionary<long, double>();
                foreach (var l in data.Lines)
                {
                    if (l.Elem < 0 || l.Elem >= data.Elements.Count || l.Width < 0) continue;
                    long eid = data.Elements[l.Elem].Id;
                    double w;
                    if (!widthByElemId.TryGetValue(eid, out w) || l.Width > w) widthByElemId[eid] = l.Width;
                }
                int hit = 0;
                foreach (var kv in penByElem)
                {
                    double w;
                    bool got = widthByElemId.TryGetValue(kv.Key, out w);
                    if (got) hit++;
                    outSamples.Add(new WeightSample(kv.Value, sc, got ? w : -1));
                }
                log.Add(kind + "：比例 1:" + sc + " 匯出 lines=" + data.Lines.Count + " elements=" + data.Elements.Count + " 命中探針線 " + hit + "/" + penByElem.Count);
            }
        }

        private static int Count(Document doc)
        {
            try { return new FilteredElementCollector(doc).WhereElementIsNotElementType().GetElementCount(); } catch { return -1; }
        }

        private static int SafeScale(View v) { try { return v.Scale; } catch { return 0; } }
    }
}
