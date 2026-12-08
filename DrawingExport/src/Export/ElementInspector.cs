using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;
using RevitDrawingExport.Core;

namespace RevitDrawingExport.Export
{
    /// <summary>
    /// 0.5.0：inspect_elements（唯讀）。查「某些元件在某視圖為何這樣顯示」所需的全部設定：
    ///   視圖：全部參數（Display Model、Phase、Phase Filter、Discipline…）、View Range、視圖樣板與樣板控制的參數、
    ///         過濾器（啟用／可見／覆寫）、類別隱藏；Plan Region（全文件以 OwnerViewId 收集，含被隱藏者）。
    ///   元件：元件覆寫、類別覆寫、各過濾器是否命中、是否可見、Phase 狀態、設計選項、群組、宿主、所屬 Plan Region（外框中心點在區域內）、
    ///         3D 外框、實例參數全表（選用類型參數）。
    /// 不開交易、不改模型。
    /// </summary>
    public static class ElementInspector
    {
        public static object Inspect(Document doc, View view, IList<ElementId> ids, bool includeParams, bool includeTypeParams)
        {
            ViewFrame frame;
            ViewExporter.BuildViewInfo(doc, view, out frame);

            // ---- 視圖 ----
            View template = null;
            try { if (view.ViewTemplateId != null && view.ViewTemplateId.Value > 0) template = doc.GetElement(view.ViewTemplateId) as View; } catch { }
            List<string> templateControlled = null;
            if (template != null)
            {
                templateControlled = new List<string>();
                try
                {
                    var non = new HashSet<long>(template.GetNonControlledTemplateParameterIds().Select(x => x.Value));
                    foreach (var pid in template.GetTemplateParameterIds())
                        if (!non.Contains(pid.Value)) templateControlled.Add(ParamIdName(doc, pid));
                }
                catch (Exception ex) { templateControlled.Add("error:" + ex.Message); }
            }
            ElementId phaseId = ElementId.InvalidElementId;
            try { var pp = view.get_Parameter(BuiltInParameter.VIEW_PHASE); if (pp != null) phaseId = pp.AsElementId(); } catch { }

            var filters = ReadFilters(doc, view);
            var templateFilters = template != null ? ReadFilters(doc, template) : null;

            // ---- Plan Region（本視圖＋相依視圖的主視圖） ----
            var regions = new List<PlanRegionRec>();
            var regionOwner = new Dictionary<long, string>();
            var owners = new List<View> { view };
            try { var pid = view.GetPrimaryViewId(); if (pid != null && pid.Value > 0) { var pv = doc.GetElement(pid) as View; if (pv != null) owners.Add(pv); } } catch { }
            foreach (var ov in owners)
                foreach (var e in PlanRegionReader.CollectOwned(doc, ov.Id))
                {
                    try
                    {
                        var r = PlanRegionReader.ReadPublic(doc, ov, frame, e);
                        r.Source = "host"; r.HiddenInView = !PlanRegionReader.IsVisibleIn(doc, view.Id, e.Id);
                        regions.Add(r); regionOwner[r.Id] = ov.Id == view.Id ? "view" : "primaryView";
                    }
                    catch { }
                }

            // ---- 元件 ----
            var visibleSet = new HashSet<long>();
            try
            {
                if (ids.Count > 0)
                    foreach (var vid in new FilteredElementCollector(doc, view.Id).WherePasses(new ElementIdSetFilter(ids)).ToElementIds())
                        visibleSet.Add(vid.Value);
            }
            catch { }
            var regionHits = regions.ToDictionary(r => r.Id, r => 0);
            var elems = new List<object>();
            foreach (var id in ids)
            {
                var e = doc.GetElement(id);
                if (e == null) { elems.Add(new { id = id.Value, error = "找不到元件" }); continue; }
                elems.Add(InspectOne(doc, view, e, phaseId, filters, regions, regionHits, visibleSet.Contains(id.Value), includeParams, includeTypeParams));
            }

            return new
            {
                view = new
                {
                    id = view.Id.Value, name = view.Name, viewType = view.ViewType.ToString(),
                    templateId = template != null ? template.Id.Value : -1, templateName = template != null ? template.Name : null,
                    templateControlled,
                    primaryViewId = owners.Count > 1 ? owners[1].Id.Value : -1,
                    viewRange = ViewOverrides.ReadViewRange(doc, view),
                    phase = NameOf(doc, phaseId),
                    parameters = DumpParams(view),
                },
                filters,
                templateFilters,
                planRegions = regions.Select(r => new
                {
                    id = r.Id, uid = r.Uid, owner = regionOwner[r.Id], ownerViewName = r.OwnerViewName, hiddenInView = r.HiddenInView,
                    boundarySource = r.BoundarySource, sketchZFt = double.IsNaN(r.SketchZ) ? (double?)null : r.SketchZ,
                    loops = r.Loops, loopsUv = r.LoopsUv,
                    viewRangeRaw = new { storage = r.VrStorage, asString = r.VrString, asValueString = r.VrValueString, hasValue = r.VrHasValue },
                    requestedElementsInside = regionHits[r.Id],
                    parameters = r.Params,
                }).ToList(),
                elements = elems,
            };
        }

        private static object InspectOne(Document doc, View view, Element e, ElementId phaseId, List<FilterInfo> filters,
            List<PlanRegionRec> regions, Dictionary<long, int> regionHits, bool visible, bool includeParams, bool includeTypeParams)
        {
            var catId = e.Category != null ? e.Category.Id : ElementId.InvalidElementId;
            double[] bb = null, bbView = null;
            try { var b = e.get_BoundingBox(null); if (b != null) bb = Box(b); } catch { }
            try { var b = e.get_BoundingBox(view); if (b != null) bbView = Box(b); } catch { }

            // 所屬 Plan Region：3D 外框中心點 XY 落在區域邊界內（偶奇規則，多迴圈）
            var inRegions = new List<long>();
            if (bb != null)
            {
                double cx = (bb[0] + bb[3]) / 2, cy = (bb[1] + bb[4]) / 2;
                foreach (var r in regions)
                    if (r.Loops.Count > 0 && InsideLoops(r.Loops, cx, cy)) { inRegions.Add(r.Id); regionHits[r.Id]++; }
            }

            var hits = new List<object>();
            foreach (var f in filters)
            {
                bool? passes = null; string why = null;
                try
                {
                    var fe = doc.GetElement(new ElementId(f.id));
                    if (fe is SelectionFilterElement sfe) passes = sfe.GetElementIds().Contains(e.Id);
                    else if (fe is ParameterFilterElement pfe)
                    {
                        bool catOk = catId != ElementId.InvalidElementId && pfe.GetCategories().Contains(catId);
                        if (!catOk) { passes = false; why = "類別不在過濾器內"; }
                        else { var ef = pfe.GetElementFilter(); passes = ef == null ? true : ef.PassesFilter(e); if (ef == null) why = "無規則（類別內全部命中）"; }
                    }
                }
                catch (Exception ex) { why = "error:" + ex.Message; }
                if (passes == true || why != null && why.StartsWith("error"))
                    hits.Add(new { f.id, f.name, passes, why, f.enabled, f.visible, f.overridesNonDefault });
            }

            object host = null;
            try
            {
                if (e is FamilyInstance fi)
                {
                    var h = fi.Host; var sc = fi.SuperComponent;
                    host = new
                    {
                        hostId = h != null ? h.Id.Value : -1, hostCategory = h != null && h.Category != null ? h.Category.Name : null,
                        hostLevel = h != null ? NameOf(doc, h.LevelId) : null,
                        superComponentId = sc != null ? sc.Id.Value : -1,
                    };
                }
            }
            catch { }

            string phaseStatus = null;
            try { if (phaseId != ElementId.InvalidElementId) phaseStatus = e.GetPhaseStatus(phaseId).ToString(); } catch { }
            object design = null;
            try { var d = e.DesignOption; if (d != null) design = new { id = d.Id.Value, name = d.Name, isPrimary = d.IsPrimary }; } catch { }
            object group = null;
            try { if (e.GroupId != null && e.GroupId.Value > 0) { var g = doc.GetElement(e.GroupId); group = new { id = e.GroupId.Value, name = g != null ? g.Name : null }; } } catch { }
            object stacked = null;
            try { if (e is Wall w) stacked = new { kind = w.WallType != null ? w.WallType.Kind.ToString() : null, isStackedMember = w.IsStackedWallMember, stackedOwnerId = w.StackedWallOwnerId != null ? w.StackedWallOwnerId.Value : -1 }; } catch { }

            bool? catHidden = null; object catOv = null, elOv = null; bool? isHidden = null;
            try { if (catId != ElementId.InvalidElementId) catHidden = view.GetCategoryHidden(catId); } catch { }
            try { if (catId != ElementId.InvalidElementId) catOv = Ogs(view.GetCategoryOverrides(catId)); } catch { }
            try { elOv = Ogs(view.GetElementOverrides(e.Id)); } catch { }
            try { isHidden = e.IsHidden(view); } catch { }

            Element type = null;
            try { var tid = e.GetTypeId(); if (tid != null && tid.Value > 0) type = doc.GetElement(tid); } catch { }

            return new
            {
                id = e.Id.Value, uid = SafeUid(e),
                category = e.Category != null ? e.Category.Name : null,
                bic = catId != ElementId.InvalidElementId ? ((BuiltInCategory)(int)catId.Value).ToString() : null,
                family = (type as ElementType) != null ? ((ElementType)type).FamilyName : null,
                type = type != null ? type.Name : null,
                level = NameOf(doc, e.LevelId),
                visibleInView = visible, isHidden, categoryHidden = catHidden,
                elementOverrides = elOv, categoryOverrides = catOv,
                filtersHit = hits,
                phaseCreated = NameOf(doc, e.CreatedPhaseId), phaseDemolished = NameOf(doc, e.DemolishedPhaseId), phaseStatus,
                designOption = design, group, host, wall = stacked,
                workset = SafeWorkset(doc, e),
                bbox3d = bb, bboxInView = bbView,
                inPlanRegions = inRegions,
                parameters = includeParams ? DumpParams(e) : null,
                typeParameters = includeTypeParams && type != null ? DumpParams(type) : null,
            };
        }

        public sealed class FilterInfo
        {
            public long id; public string name, kind; public bool? enabled, visible; public bool overridesNonDefault;
            public object overrides; public List<string> categories;
        }

        private static List<FilterInfo> ReadFilters(Document doc, View v)
        {
            var list = new List<FilterInfo>();
            try
            {
                foreach (var fid in v.GetFilters())
                {
                    var fe = doc.GetElement(fid);
                    var fi = new FilterInfo { id = fid.Value, name = fe != null ? fe.Name : null, kind = fe != null ? fe.GetType().Name : null };
                    try { fi.enabled = v.GetIsFilterEnabled(fid); } catch { }
                    try { fi.visible = v.GetFilterVisibility(fid); } catch { }
                    try { var o = v.GetFilterOverrides(fid); fi.overrides = Ogs(o); fi.overridesNonDefault = NonDefault(o); } catch { }
                    try
                    {
                        if (fe is ParameterFilterElement pfe)
                            fi.categories = pfe.GetCategories().Select(c => { var cat = Category.GetCategory(doc, c); return cat != null ? cat.Name : c.Value.ToString(CultureInfo.InvariantCulture); }).ToList();
                    }
                    catch { }
                    list.Add(fi);
                }
            }
            catch { }
            return list;
        }

        private static bool NonDefault(OverrideGraphicSettings o)
        {
            return o.ProjectionLineWeight != OverrideGraphicSettings.InvalidPenNumber || o.CutLineWeight != OverrideGraphicSettings.InvalidPenNumber
                || o.Halftone || o.Transparency != 0 || o.ProjectionLineColor.IsValid || o.CutLineColor.IsValid
                || o.ProjectionLinePatternId.Value > 0 || o.CutLinePatternId.Value > 0 || o.DetailLevel != ViewDetailLevel.Undefined
                || o.CutForegroundPatternId.Value > 0 || o.SurfaceForegroundPatternId.Value > 0;
        }

        private static object Ogs(OverrideGraphicSettings o)
        {
            if (o == null) return null;
            return new
            {
                nonDefault = NonDefault(o),
                projLineWeight = o.ProjectionLineWeight, cutLineWeight = o.CutLineWeight,
                projLineColor = Col(o.ProjectionLineColor), cutLineColor = Col(o.CutLineColor),
                projLinePattern = o.ProjectionLinePatternId.Value, cutLinePattern = o.CutLinePatternId.Value,
                halftone = o.Halftone, transparency = o.Transparency, detailLevel = o.DetailLevel.ToString(),
                cutFgPattern = o.CutForegroundPatternId.Value, surfaceFgPattern = o.SurfaceForegroundPatternId.Value,
            };
        }

        private static string Col(Color c) { try { return c != null && c.IsValid ? string.Format("#{0:x2}{1:x2}{2:x2}", c.Red, c.Green, c.Blue) : null; } catch { return null; } }
        private static double[] Box(BoundingBoxXYZ b)
        {
            double x0 = double.MaxValue, y0 = double.MaxValue, z0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue, z1 = double.MinValue;
            foreach (var x in new[] { b.Min.X, b.Max.X }) foreach (var y in new[] { b.Min.Y, b.Max.Y }) foreach (var z in new[] { b.Min.Z, b.Max.Z })
                    {
                        var p = b.Transform.OfPoint(new XYZ(x, y, z));
                        x0 = Math.Min(x0, p.X); y0 = Math.Min(y0, p.Y); z0 = Math.Min(z0, p.Z);
                        x1 = Math.Max(x1, p.X); y1 = Math.Max(y1, p.Y); z1 = Math.Max(z1, p.Z);
                    }
            return new[] { Math.Round(x0, 5), Math.Round(y0, 5), Math.Round(z0, 5), Math.Round(x1, 5), Math.Round(y1, 5), Math.Round(z1, 5) };
        }

        public static bool InsideLoops(List<double[]> loops, double x, double y)
        {
            bool inside = false;
            foreach (var l in loops)
            {
                int n = l.Length / 2;
                for (int i = 0, j = n - 1; i < n; j = i++)
                {
                    double xi = l[2 * i], yi = l[2 * i + 1], xj = l[2 * j], yj = l[2 * j + 1];
                    if ((yi > y) != (yj > y) && x < (xj - xi) * (y - yi) / (yj - yi) + xi) inside = !inside;
                }
            }
            return inside;
        }

        private static string NameOf(Document doc, ElementId id)
        {
            try { if (id == null || id.Value <= 0) return null; var e = doc.GetElement(id); return e != null ? e.Name : null; } catch { return null; }
        }
        private static string SafeUid(Element e) { try { return e.UniqueId; } catch { return null; } }
        private static string SafeWorkset(Document doc, Element e)
        {
            try { if (!doc.IsWorkshared) return null; var ws = doc.GetWorksetTable().GetWorkset(e.WorksetId); return ws != null ? ws.Name : null; } catch { return null; }
        }

        private static string ParamIdName(Document doc, ElementId pid)
        {
            try
            {
                if (pid.Value < 0) return LabelUtils.GetLabelFor((BuiltInParameter)(int)pid.Value) + " (" + ((BuiltInParameter)(int)pid.Value) + ")";
                var pe = doc.GetElement(pid); return pe != null ? pe.Name : pid.Value.ToString(CultureInfo.InvariantCulture);
            }
            catch { return pid.Value.ToString(CultureInfo.InvariantCulture); }
        }

        private static List<string[]> DumpParams(Element e)
        {
            var list = new List<string[]>();
            try
            {
                foreach (Parameter pa in e.Parameters)
                {
                    try
                    {
                        string name = pa.Definition != null ? pa.Definition.Name : "?";
                        string val;
                        switch (pa.StorageType)
                        {
                            case StorageType.String: val = pa.AsString(); break;
                            case StorageType.Integer: val = pa.AsValueString() ?? pa.AsInteger().ToString(CultureInfo.InvariantCulture); break;
                            case StorageType.Double: val = (pa.AsValueString() ?? "") + " | " + pa.AsDouble().ToString("0.######", CultureInfo.InvariantCulture); break;
                            case StorageType.ElementId:
                                var eid = pa.AsElementId(); string nm = null;
                                try { nm = pa.AsValueString(); } catch { }
                                val = "id:" + eid.Value + (nm != null ? " " + nm : ""); break;
                            default: val = null; break;
                        }
                        list.Add(new[] { name, val });
                    }
                    catch { }
                }
            }
            catch { }
            return list.OrderBy(x => x[0], StringComparer.Ordinal).ToList();
        }
    }
}
