using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Newtonsoft.Json.Linq;
using RevitDrawingExport.Core;
using static RevitDrawingExport.Export.AnnotationExportCommon;

namespace RevitDrawingExport.Export
{
    /// <summary>
    /// 0.7.9 唯讀 export_tags：一張視圖內所有標籤（IndependentTag、RoomTag、AreaTag、SpaceTag）的定義，
    /// 供網頁端重畫標籤（被標元件、標籤頭位置、引線、顯示文字、標籤族群符號類型）。不開交易、不改模型。
    /// 座標：每個點輸出 <c>{xy, uv}</c>——xy＝Revit 世界座標 X、Y（公尺），uv＝視圖座標（u 向右、v 向上，相對視圖原點，公尺；與 export_view_2d 同座標系）。
    /// 標籤框／圓／六角的形狀不在這裡：<c>symbolId</c> 是標籤族群類型，形狀請用 export_family_symbols 的資料包（0.7.7 起座標已修）。
    /// </summary>
    public static class TagExporter
    {
        /// <summary>
        /// 視圖內全部標籤（0.7.13 由 Export 抽出，export_tag_symbols 共用）。
        /// 0.7.10：RoomTag／AreaTag／SpaceTag 不能用 OfClass(具體類別)（ArgumentException：存在於 API 但不在 Revit 原生物件模型），
        /// 0.7.9 實測因此漏掉全部 14 個 Room Tag。改：①OfClass(IndependentTag) ②OfClass(SpatialElementTag)（例外訊息建議的基底類別）
        /// ③再用三個類別（OST_RoomTags／OST_AreaTags／OST_MEPSpaceTags）補收，依 id 去重，最後只留 IndependentTag／SpatialElementTag。
        /// </summary>
        internal static List<Element> CollectTags(Document doc, View view, List<string> warnings)
        {
            var tags = new List<Element>();
            var seen = new HashSet<long>();
            Action<string, Func<IEnumerable<Element>>, bool> collect = (label, get, warnOnFail) =>
            {
                try
                {
                    foreach (var e in get())
                        if ((e is IndependentTag || e is SpatialElementTag) && seen.Add(e.Id.Value)) tags.Add(e);
                }
                catch (Exception ex) { if (warnOnFail) warnings.Add("列舉 " + label + " 失敗：" + ex.GetType().Name + " " + ex.Message); }
            };
            collect("IndependentTag", () => new FilteredElementCollector(doc, view.Id).OfClass(typeof(IndependentTag)).ToElements(), true);
            collect("SpatialElementTag", () => new FilteredElementCollector(doc, view.Id).OfClass(typeof(SpatialElementTag)).ToElements(), true);
            foreach (var bic in new[] { BuiltInCategory.OST_RoomTags, BuiltInCategory.OST_AreaTags, BuiltInCategory.OST_MEPSpaceTags })
            {
                var b = bic;
                collect(b.ToString(), () => new FilteredElementCollector(doc, view.Id).OfCategory(b).WhereElementIsNotElementType().ToElements(), true);
            }
            return tags.OrderBy(e => e.Id.Value).ToList();
        }

        public static JObject Export(Document doc, View view)
        {
            var warnings = new List<string>();
            var notes = new List<string>();
            ViewFrame frame;
            var vinfo = ViewExporter.BuildViewInfo(doc, view, out frame);

            var tags = CollectTags(doc, view, warnings);

            var arr = new JArray();
            var byCat = new SortedDictionary<string, int>(StringComparer.Ordinal);
            int nLeader = 0, nOrphan = 0, nNoText = 0, nNoTarget = 0, nLink = 0;

            foreach (var e in tags)
            {
                try
                {
                    var o = new JObject { ["id"] = e.Id.Value, ["uniqueId"] = SafeUid(e), ["kind"] = AnnotationExportMath.TagKindFromTypeName(e.GetType().Name) };
                    try { if (e.Category != null) { o["category"] = e.Category.Name; var b = BicName(e.Category); if (b != null) o["bic"] = b; } } catch { }
                    string cat = o["category"] != null ? (string)o["category"] : o["kind"].ToString();
                    int c; byCat.TryGetValue(cat, out c); byCat[cat] = c + 1;

                    // 標籤族群符號類型（形狀請用 export_family_symbols 的資料包）
                    try
                    {
                        var tid = e.GetTypeId();
                        var ty = tid != null && tid.Value > 0 ? doc.GetElement(tid) as ElementType : null;
                        if (ty != null)
                        {
                            o["symbolId"] = ty.Id.Value; o["typeName"] = SafeName(ty);
                            try { o["familyName"] = ty.FamilyName; } catch { }
                        }
                    }
                    catch { }

                    var bb = TryRef(() => e.get_BoundingBox(view));
                    if (bb != null) o["bbox"] = new JObject { ["min"] = Pt(bb.Min, frame), ["max"] = Pt(bb.Max, frame) };

                    var it = e as IndependentTag;
                    var st = e as SpatialElementTag;
                    if (it != null) FillIndependent(doc, it, o, frame, warnings, ref nLeader, ref nOrphan, ref nNoText, ref nNoTarget, ref nLink);
                    else if (st != null) FillSpatial(doc, st, o, frame, warnings, ref nLeader, ref nOrphan, ref nNoText, ref nNoTarget, ref nLink);
                    arr.Add(o);
                }
                catch (Exception ex) { warnings.Add("標籤 " + e.Id.Value + " 讀取失敗：" + ex.GetType().Name + " " + ex.Message); }
            }

            notes.Add("標籤頭位置 tagHead＝TagHeadPosition（標籤元件的定位點，不一定是文字或框的中心；框的大小請用 symbolId 對應 export_family_symbols 資料包，或 bbox）。bbox＝Element.get_BoundingBox(view) 的 Min／Max（座標系未用實機驗證）。");
            notes.Add("引線：IndependentTag 只有 LeaderEndCondition＝Free 才有 leaderEnd（GetLeaderEnd）；Attached（貼附被標元件）的引線端點 Revit API 不提供，leaderEnd＝null。leaderElbow 只有該引線有折點（HasLeaderElbow）才有。RoomTag／AreaTag／SpaceTag 用 LeaderEnd／LeaderElbow（HasLeader／HasElbow 為 true 才輸出）。");
            notes.Add("標籤收集（0.7.10 起）：OfClass(IndependentTag)＋OfClass(SpatialElementTag)＋OfCategory(OST_RoomTags／OST_AreaTags／OST_MEPSpaceTags) 補收，依 id 去重（0.7.9 對 RoomTag／AreaTag／SpaceTag 用 OfClass(具體類別) 被 Revit 拒絕而漏收）。0.7.12 起 OfClass(SpatialElementTag) 失敗也記 warnings；0.7.10 實測 Room Tags 14 個都收到、warnings 空，但當時該路徑失敗不記警告，無法分辨是 OfClass(SpatialElementTag) 還是 OfCategory 收到的。");
            notes.Add("顯示文字 text＝TagText（IndependentTag 沒有 tag behavior 或 RoomTag 等讀取失敗時為 null，並計入 stats.noText）；多行文字以換行串接。");
            notes.Add("被標元件 targets[]：IndependentTag＝GetTaggedReferences（每個參照一筆；多參照標籤有多筆）；RoomTag 等＝SpatialElement。連結模型內的被標元件有 linkInstanceId／linkedElementId，uniqueId 取自連結文件。");

            return new JObject
            {
                ["schema"] = "drawing2d-tags",
                ["version"] = 1,
                ["units"] = "m",
                ["source"] = new JObject
                {
                    ["kind"] = "plugin-export_tags",
                    ["exporter"] = "RevitDrawingExport " + Server.CommandRouter.Version,
                    ["document"] = doc.Title,
                    ["note"] = "由 export_tags 直接從 Revit 模型讀取（IndependentTag／SpatialElementTag），不是從 export_view_2d 答案線反推。",
                },
                ["view"] = new JObject
                {
                    ["id"] = view.Id.Value, ["uniqueId"] = view.UniqueId, ["name"] = view.Name, ["viewType"] = vinfo.ViewType, ["scale"] = vinfo.Scale,
                    ["origin"] = new JArray(Round(vinfo.Origin.X * FtToM), Round(vinfo.Origin.Y * FtToM), Round(vinfo.Origin.Z * FtToM)),
                },
                ["tags"] = arr,
                ["stats"] = new JObject
                {
                    ["tags"] = arr.Count, ["byCategory"] = JObject.FromObject(byCat), ["withLeader"] = nLeader, ["orphaned"] = nOrphan,
                    ["noText"] = nNoText, ["noTarget"] = nNoTarget, ["linkTargets"] = nLink,
                },
                ["notes"] = new JArray(notes.Cast<object>().ToArray()),
                ["warnings"] = new JArray(warnings.Cast<object>().ToArray()),
            };
        }

        private static void FillIndependent(Document doc, IndependentTag t, JObject o, ViewFrame frame, List<string> warnings,
            ref int nLeader, ref int nOrphan, ref int nNoText, ref int nNoTarget, ref int nLink)
        {
            o["tagHead"] = Pt(TryRef(() => t.TagHeadPosition), frame);
            var ori = TryRef(() => t.TagOrientation.ToString()); if (ori != null) o["orientation"] = ori;
            var rot = Try(() => t.RotationAngle); if (rot.HasValue) o["rotationDeg"] = AnnotationExportMath.RadToDeg(rot.Value);
            var hl = Try(() => t.HasLeader); o["hasLeader"] = Bool(hl); if (hl == true) nLeader++;
            var lec = TryRef(() => t.LeaderEndCondition.ToString()); o["leaderEndCondition"] = Str(lec);
            var orph = Try(() => t.IsOrphaned); o["isOrphaned"] = Bool(orph); if (orph == true) nOrphan++;
            o["isMultiCategory"] = Bool(Try(() => t.IsMulticategoryTag)); o["isMaterialTag"] = Bool(Try(() => t.IsMaterialTag));
            var txt = TryRef(() => t.TagText); o["text"] = Str(txt); if (txt == null) nNoText++;

            var targets = new JArray();
            IList<Reference> refs = null;
            try { refs = t.GetTaggedReferences(); } catch (Exception ex) { warnings.Add("標籤 " + t.Id.Value + " GetTaggedReferences 失敗：" + ex.GetType().Name + " " + ex.Message); }
            bool free = lec == "Free";
            if (refs != null)
            {
                foreach (var r in refs)
                {
                    try
                    {
                        var to = new JObject();
                        var brief = ElementBrief(doc, r.ElementId, r.LinkedElementId);
                        foreach (var kv in brief) to[kv.Key] = kv.Value;
                        if (brief["linkInstanceId"] != null) nLink++;
                        var rt = TryRef(() => r.ElementReferenceType.ToString()); if (rt != null) to["referenceType"] = rt;
                        // 引線端點（Free 才有）與折點
                        to["leaderEnd"] = free ? Pt(TryRef(() => t.GetLeaderEnd(r)), frame) : JValue.CreateNull();
                        bool? hasElbow = Try(() => t.HasLeaderElbow(r));
                        to["hasLeaderElbow"] = Bool(hasElbow);
                        to["leaderElbow"] = hasElbow == true ? Pt(TryRef(() => t.GetLeaderElbow(r)), frame) : JValue.CreateNull();
                        to["leaderVisible"] = Bool(Try(() => t.IsLeaderVisible(r)));
                        targets.Add(to);
                    }
                    catch (Exception ex) { warnings.Add("標籤 " + t.Id.Value + " 被標參照讀取失敗：" + ex.GetType().Name + " " + ex.Message); }
                }
            }
            else
            {
                // 後備：只有本文件內的被標元件 id
                try
                {
                    foreach (var id in t.GetTaggedLocalElementIds())
                    {
                        var to = ElementBrief(doc, id, null);
                        to["leaderEnd"] = JValue.CreateNull(); to["leaderElbow"] = JValue.CreateNull();
                        targets.Add(to);
                    }
                }
                catch { }
            }
            o["targets"] = targets;
            if (targets.Count == 0) nNoTarget++;
        }

        private static void FillSpatial(Document doc, SpatialElementTag t, JObject o, ViewFrame frame, List<string> warnings,
            ref int nLeader, ref int nOrphan, ref int nNoText, ref int nNoTarget, ref int nLink)
        {
            o["tagHead"] = Pt(TryRef(() => t.TagHeadPosition), frame);
            var ori = TryRef(() => t.TagOrientation.ToString()); if (ori != null) o["orientation"] = ori;
            var rot = Try(() => t.RotationAngle); if (rot.HasValue) o["rotationDeg"] = AnnotationExportMath.RadToDeg(rot.Value);
            var hl = Try(() => t.HasLeader); o["hasLeader"] = Bool(hl); if (hl == true) nLeader++;
            var he = Try(() => t.HasElbow); o["hasLeaderElbow"] = Bool(he);
            o["leaderEnd"] = hl == true ? Pt(TryRef(() => t.LeaderEnd), frame) : JValue.CreateNull();
            o["leaderElbow"] = hl == true && he == true ? Pt(TryRef(() => t.LeaderElbow), frame) : JValue.CreateNull();
            var orph = Try(() => t.IsOrphaned); o["isOrphaned"] = Bool(orph); if (orph == true) nOrphan++;
            var txt = TryRef(() => t.TagText); o["text"] = Str(txt); if (txt == null) nNoText++;
            var link = Try(() => t.IsTaggingLink); o["isTaggingLink"] = Bool(link);

            var targets = new JArray();
            try
            {
                // SpatialElementTag.SpatialElement 在 2024 的參考組件沒有公開（XML 文件有、編譯不到），改用各子類別的屬性
                Element se = null;
                var rt = t as Autodesk.Revit.DB.Architecture.RoomTag;
                var at = t as AreaTag;
                var sp = t as Autodesk.Revit.DB.Mechanical.SpaceTag;
                if (rt != null) se = rt.Room; else if (at != null) se = at.Area; else if (sp != null) se = sp.Space;
                if (se != null)
                {
                    var to = ElementBrief(doc, se.Id, null);
                    try { to["name"] = se.Name; } catch { }
                    try { var num = se.get_Parameter(BuiltInParameter.ROOM_NUMBER); if (num != null) to["number"] = num.AsString(); } catch { }
                    targets.Add(to);
                }
                else if (link == true) { targets.Add(new JObject { ["linked"] = true }); nLink++; }
            }
            catch (Exception ex) { warnings.Add("標籤 " + t.Id.Value + " SpatialElement 讀取失敗：" + ex.GetType().Name + " " + ex.Message); }
            o["targets"] = targets;
            if (targets.Count == 0) nNoTarget++;
        }
    }
}
