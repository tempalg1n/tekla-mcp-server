using System.Collections.Generic;
using TeklaMcp.Core.Models;

namespace TeklaMcp.Core;

/// <summary>
/// Abstraction over a single open Tekla Structures model.
///
/// There are two implementations:
///   * <c>MockTeklaModelService</c>  — cross-platform, returns synthetic data so the
///     MCP server can run on machines without Tekla (e.g. macOS).
///   * <c>TeklaModelService</c>      — Windows + .NET Framework, backed by the
///     Tekla Open API (Tekla.Structures.Model).
///
/// The MCP tool layer depends ONLY on this interface, so the same tools work against
/// either backend. All methods are synchronous and may block while talking to Tekla.
/// Implementations should never throw for "nothing found" — return empty collections
/// or <c>null</c> as documented.
/// </summary>
public interface ITeklaModelService
{
    /// <summary>
    /// Probe whether a Tekla model is open and reachable. Cheap; safe to call first.
    /// Never throws — failures are reported via <see cref="ConnectionInfo.Connected"/>
    /// and <see cref="ConnectionInfo.Message"/>.
    /// </summary>
    ConnectionInfo GetConnectionInfo();

    /// <summary>
    /// The model a write would go to right now: name, path and — when it can be told apart —
    /// the Tekla process. The tool layer calls it before every write/preview to stamp the result
    /// and to refuse a mismatching <c>expectedModelPath</c> before anything is written. Throws
    /// when there is no connection (the write could not happen either).
    /// </summary>
    WriteTarget GetWriteTarget();

    /// <summary>
    /// Values of advanced options (XS_* variables) as the running Tekla resolves them for the open
    /// model — environment, firm, project and model levels already merged by Tekla. An unknown
    /// option is <see cref="AdvancedOptionValue.Found"/>=false, never an error. With
    /// <paramref name="asPaths"/> the value is also split into paths by Tekla's own rules.
    /// </summary>
    IReadOnlyList<AdvancedOptionValue> GetAdvancedOptions(IReadOnlyList<string> names, bool asPaths);

    /// <summary>
    /// One page of an environment catalog: library/parametric profiles, materials, components or
    /// UDA definitions (<see cref="CatalogQuery.Kind"/>). Paged by catalog offset
    /// (<see cref="CatalogListResult.NextCursor"/>); an unknown kind or a failed read is reported in
    /// <see cref="CatalogListResult.Message"/>.
    /// </summary>
    CatalogListResult ListCatalog(CatalogQuery query);

    /// <summary>
    /// The Tekla Open API assemblies (and XML docs) on this machine that the offline API reference
    /// can be generated from — without connecting to Tekla. Null when there are none. Never throws.
    /// </summary>
    ApiReferenceSource? GetApiReferenceSource();

    /// <summary>
    /// Save the open model (ModelHandler.Save) with <paramref name="comment"/>. Preview unless
    /// <paramref name="apply"/>; the preview reports whether there are unsaved changes.
    /// </summary>
    ModelFileOperationResult SaveModel(string? comment, bool apply);

    /// <summary>
    /// Switch Tekla to the model in <paramref name="modelFolder"/> (ModelHandler.Open — which
    /// DISCARDS unsaved changes of the current model). Preview unless <paramref name="apply"/>;
    /// with unsaved changes the call is refused unless <paramref name="discardUnsavedChanges"/>.
    /// </summary>
    ModelFileOperationResult OpenModel(string modelFolder, bool openAutoSaved, bool discardUnsavedChanges, bool apply);

    /// <summary>
    /// Aggregate statistics over every object in the model (counts by type/class/
    /// profile/material and total weight). Implementations must stream — never build an
    /// in-memory list of all objects. <paramref name="includeWeights"/> false skips the
    /// per-object weight lookup (much faster on huge models); <paramref name="maxObjects"/>
    /// caps the scan and marks the result <see cref="ModelSummary.Truncated"/>.
    /// </summary>
    ModelSummary GetModelSummary(bool includeWeights = true, int? maxObjects = null);

    /// <summary>
    /// Read-only numbering status (issue #23): whether numbering of the whole model is up to
    /// date, plus the status of up to <see cref="NumberingStatus.ObjectLimit"/> parts/assemblies
    /// by GUID. Never numbers or changes anything. A GUID not in the model is reported with
    /// Found=false, not as an error; a failed status call leaves its value null with a message.
    /// </summary>
    NumberingStatus GetNumberingStatus(IReadOnlyList<string>? guids);

    /// <summary>Read <c>Model.GetProjectInfo()</c> plus optional project UDAs (issue #60 B3).</summary>
    ProjectInfoDto GetProjectInfo(IReadOnlyList<string>? udaNames = null);

    /// <summary>
    /// Count objects matching <paramref name="query"/> WITHOUT materializing them.
    /// Implementations should use the cheapest possible path (e.g. an enumerator size for
    /// an unfiltered count) and must not read properties the query does not filter on.
    /// </summary>
    int CountObjects(ObjectQuery query);

    /// <summary>
    /// Return up to <paramref name="limit"/> objects (<c>null</c> = all). Large models
    /// can hold tens of thousands of objects, so callers should pass a sensible limit.
    /// </summary>
    IReadOnlyList<ModelObjectInfo> GetAllObjects(int? limit = null);

    /// <summary>Return objects matching <paramref name="query"/>. Empty filter = all.</summary>
    IReadOnlyList<ModelObjectInfo> FindObjects(ObjectQuery query, int? limit = null);

    /// <summary>Look up a single object by its Tekla GUID. Returns <c>null</c> if not found.</summary>
    ModelObjectInfo? GetObjectByGuid(string guid);

    /// <summary>
    /// Read arbitrary named properties for one object by GUID: report properties
    /// (e.g. VOLUME, AREA, HEIGHT), UDAs, or built-ins (GUID, ID, NAME, CLASS, PROFILE,
    /// MATERIAL, WEIGHT, LENGTH, ASSEMBLY_POS). Unknown/blank names are skipped. Uses the
    /// same name resolution as the attribute filters, so any name usable in a filter works.
    /// </summary>
    ObjectUdaResult GetProperties(string guid, IReadOnlyList<string> names);

    /// <summary>Objects currently selected by the user in the Tekla Structures UI.</summary>
    IReadOnlyList<ModelObjectInfo> GetSelectedObjects();

    /// <summary>
    /// Read semantic metadata and world geometry for reference-model objects. Reference objects
    /// are addressed by integer Tekla IDs because their Tekla GUID is commonly empty, or by
    /// external IFC GlobalIds via <paramref name="externalGuids"/>. When
    /// <paramref name="useSelection"/> is true, <paramref name="ids"/> may be empty.
    /// Face data is best-effort and capped per object; failures are returned in each DTO.
    /// When the Open API cannot deliver geometry, implementations should fall back to parsing
    /// the reference IFC file itself for placement + overall dimensions.
    /// </summary>
    IReadOnlyList<ReferenceGeometryInfo> GetReferenceGeometry(
        IReadOnlyList<int> ids,
        bool useSelection = false,
        int maxObjects = 20,
        int maxFacesPerObject = 100,
        int maxTotalFaces = 1000,
        int maxTotalPoints = 20000,
        IReadOnlyList<string>? externalGuids = null);

    /// <summary>
    /// Select objects in the Tekla UI by query and return a lightweight result snapshot.
    /// Implementations should be best-effort and return an empty selection on failure.
    /// </summary>
    SelectionResult SelectObjects(ObjectQuery query, int? limit = null);

    /// <summary>
    /// Search candidate attributes by known value (for "which field stores X?" discovery).
    /// Implementations should inspect common report properties and UDAs, and must report the
    /// scan scope honestly (<see cref="AttributeSearchResult.ScannedObjects"/> /
    /// <see cref="AttributeSearchResult.Truncated"/>) so an empty match list is never mistaken
    /// for "the value does not exist". <paramref name="partsOnly"/> (default) restricts the
    /// scan to physical parts — attributes live on parts in almost every real workflow, and a
    /// mixed scan burns the object budget on control points and welds.
    /// </summary>
    AttributeSearchResult FindAttributesByValue(
        string value,
        IReadOnlyList<string>? candidateAttributeNames = null,
        bool exactMatch = false,
        int? objectLimit = 2000,
        int? resultLimit = 50,
        bool partsOnly = true,
        bool useSelection = false);

    /// <summary>
    /// Stream count + total weight per group over objects matching <paramref name="query"/>,
    /// WITHOUT materializing DTOs and without reading solids. <paramref name="groupBy"/>:
    /// 'type', 'class', 'profile', 'material', 'name', 'assembly' (ASSEMBLY_POS),
    /// 'uda:NAME' (group by a user-defined attribute), 'attr:NAME' (any report/UDA/built-in
    /// name), or null/'all' for a single overall bucket. Unknown keys are reported via
    /// <see cref="AggregationResult.Message"/>, never thrown.
    /// <paramref name="partsOnly"/> (default) pre-filters the scan to physical parts when the
    /// query names no type. <paramref name="maxObjects"/> caps one call;
    /// <paramref name="cursor"/> resumes a capped scan (see <see cref="AggregationResult"/>).
    /// </summary>
    AggregationResult AggregateBy(
        ObjectQuery query,
        string? groupBy,
        int? limit = 100,
        string? cursor = null,
        int? maxObjects = null,
        bool partsOnly = true);

    /// <summary>
    /// Sample objects matching <paramref name="query"/> and report which UDA fields exist,
    /// how filled they are, and their most frequent values. The expensive per-object
    /// "read all UDAs" call limits this to <paramref name="sampleSize"/> objects;
    /// implementations should spread the sample across part types when the query names no
    /// type, and must set <see cref="UdaDiscoveryResult.Truncated"/> when the scope was larger
    /// than the sample.
    /// </summary>
    UdaDiscoveryResult DiscoverUdas(
        ObjectQuery query,
        int sampleSize = 200,
        int topValuesPerField = 5,
        bool partsOnly = true);

    /// <summary>
    /// Analyze how members of a profile connect to neighboring elements near beam ends.
    /// Returns unique connection signatures and their frequencies.
    /// </summary>
    ProfileConnectionSummary AnalyzeConnectionsForProfile(
        string profile,
        double toleranceMm = 50,
        int? limit = 1000);

    /// <summary>
    /// Read specified UDA fields from one object by GUID.
    /// </summary>
    ObjectUdaResult GetObjectUdas(string guid, IReadOnlyList<string> udaNames);

    /// <summary>
    /// Set UDA fields on one object by GUID. By default, implementations should support
    /// preview mode when <paramref name="apply"/> is false.
    /// </summary>
    UdaOperationResult SetObjectUdas(string guid, IReadOnlyDictionary<string, string> updates, bool apply);

    /// <summary>
    /// Set UDA fields on objects matching a query. By default, implementations should
    /// support preview mode when <paramref name="apply"/> is false.
    /// </summary>
    UdaOperationResult SetUdas(
        ObjectQuery query,
        IReadOnlyDictionary<string, string> updates,
        bool apply,
        int? limit = null);

    // -- File exchange --------------------------------------------------------------------
    //
    // These three are the ONLY sanctioned file access in the server. They exist because a
    // geometric reconciliation moves tens of MB of geometry out and tens of thousands of
    // GUID→UDA pairs back in, and an MCP tool response is an LLM context — the wrong pipe by
    // one to two orders of magnitude. Data therefore NEVER appears in their results, only
    // counters. Paths are validated by TeklaMcp.Core.FileExchange.FilePathPolicy.

    /// <summary>
    /// Stream objects matching <paramref name="query"/> into a file on disk, one record per
    /// object, and return counters only. Implementations must stream (never materialize the
    /// model) and must pay only for the fields the request asks for — a solid AABB costs a
    /// <c>GetSolid()</c> per object. <see cref="ExportRequest.MaxObjects"/> caps one call and
    /// <see cref="ExportRequest.Cursor"/> resumes it, exactly like
    /// <see cref="AggregateBy"/>; continuation calls must pass
    /// <see cref="ExportRequest.Append"/> so pages land in the same file. Never throws —
    /// failures are reported in <see cref="ExportResult.Message"/>.
    /// </summary>
    ExportResult ExportObjectsToFile(ObjectQuery query, ExportRequest request);

    /// <summary>
    /// Apply UDA values from a jsonl/csv file keyed by Tekla GUID. Honors preview-by-default
    /// (<see cref="UdaFileWriteRequest.Apply"/>) and, by default, refuses to overwrite a UDA
    /// that already holds a value. Rows whose GUID is missing from the model are skipped or
    /// fail the run per <see cref="UdaFileWriteRequest.OnMissing"/>. Never throws.
    /// </summary>
    UdaFileWriteResult SetUdasFromFile(UdaFileWriteRequest request);

    /// <summary>
    /// Stream reference-model (IFC) objects into a file: external GUID, entity, names, world
    /// AABB and placement, with the same paging contract as
    /// <see cref="ExportObjectsToFile"/>. Uses the same best-effort geometry resolution as
    /// <see cref="GetReferenceGeometry"/> (Open API first, reference IFC file as fallback), so
    /// per-object <see cref="ReferenceGeometryInfo.AabbSource"/> /
    /// <see cref="ReferenceGeometryInfo.PlacementSource"/> land in the file and the caller can
    /// tell exact geometry from an estimate. Never throws.
    /// </summary>
    ExportResult ExportReferenceObjectsToFile(ReferenceExportRequest request);

    /// <summary>
    /// Export the model (or selected/specified GUIDs) to an IFC4 file under the file-exchange
    /// allow-list (issue #48 §3; Tekla 2022+). Preview unless <paramref name="apply"/>.
    /// </summary>
    IfcExportResult ExportIfc(IfcExportRequest request, bool apply);

    // -- Geometry / grids -----------------------------------------------------------------

    /// <summary>
    /// Read the model's grid lines (labels + coordinates), so callers can translate human
    /// axis references into coordinates. Best-effort; returns an empty list if no grids.
    /// </summary>
    IReadOnlyList<GridLineInfo> GetGrids();

    /// <summary>
    /// Resolve a model point from an X-axis label, a Y-axis label and an elevation (mm),
    /// using <see cref="GetGrids"/>. <see cref="PointResult.Resolved"/> is false if a label
    /// is not found.
    /// </summary>
    PointResult ResolvePoint(string axisXLabel, string axisYLabel, double z);

    /// <summary>
    /// Exact centerline geometry of one part, for dimensioning curved members: lines and arcs
    /// (on the live backend a PolyBeam's own <c>GetCenterLinePolycurve()</c>), arcs merged per
    /// physical bend, inner/outer arcs of round sections, the modelled contour with chamfers,
    /// and — when <see cref="PartCurveGeometryRequest.WantsView"/> — the same geometry in the
    /// coordinates of an active-drawing view. Derived values come from
    /// <c>TeklaMcp.Core.Geometry.CurveMath</c> so both backends compute identically. Never
    /// throws: an unknown GUID gives <see cref="PartCurveGeometry.Found"/> = false, and view
    /// problems (no active drawing, unknown view) become warnings next to the model geometry.
    /// </summary>
    PartCurveGeometry GetPartCurveGeometry(PartCurveGeometryRequest request);

    /// <summary>
    /// Faces, loops and vertices of part solids in GLOBAL mm, one entry per requested GUID (a GUID
    /// that is not a part comes back <see cref="PartSolidGeometry.Found"/>=false). Capped by
    /// <see cref="PartSolidRequest.MaxFaces"/>/<see cref="PartSolidRequest.MaxPoints"/>; a capped
    /// solid says so in <see cref="PartSolidGeometry.Truncated"/>.
    /// </summary>
    IReadOnlyList<PartSolidGeometry> GetPartSolids(PartSolidRequest request);

    // -- Visual context ---------------------------------------------------------------------
    //
    // Agents otherwise reason about the model only through property lists. These two give them
    // a picture: a schematic drawn by TeklaMcp.Core.Rendering from raw geometry (identical on
    // both backends), and a capture of what Tekla itself renders in a model view.

    /// <summary>
    /// Raw drawable geometry for <c>tekla_render_schematic</c>: focus objects matching
    /// <see cref="SchematicSceneRequest.Query"/> (GUIDs are looked up directly, never by a
    /// whole-model scan), context parts inside the focus box grown by
    /// <see cref="SchematicSceneRequest.ContextMarginMm"/> (or inside
    /// <see cref="SchematicSceneRequest.Region"/>), and the grids with real labels and origins.
    /// With no scope at all the whole model is context (an overview), capped by
    /// <see cref="SchematicSceneRequest.MaxContextObjects"/>. Cheap geometry only — reference
    /// lines, contours, bolt positions; a solid AABB only as a bounded fallback for other part
    /// types. Coverage (caps, missing GUIDs, objects without geometry) is reported, never hidden.
    /// Never throws: failures go into <see cref="SchematicScene.Message"/>.
    /// </summary>
    SchematicScene GetSchematicScene(SchematicSceneRequest request);

    /// <summary>
    /// Picture of a model view for <c>tekla_capture_view</c>. The live backend captures the
    /// pixels Tekla rendered in the target view's own window (PrintWindow, never a screen copy,
    /// so other applications' windows cannot leak into it); optionally zooms to, colours and
    /// numbers target objects and rotates the camera first, and by default restores camera and
    /// colours afterwards. Only a view that is visible on screen can be captured. The mock backend
    /// returns a schematic stand-in and says so (<see cref="ViewCaptureResult.Source"/>). Never
    /// throws: failures go into <see cref="ViewCaptureResult.Message"/>.
    /// </summary>
    ViewCaptureResult CaptureView(ViewCaptureRequest request);

    /// <summary>
    /// Picture of the ACTIVE drawing for <c>tekla_capture_drawing</c>: the whole sheet, one view's
    /// frame (<see cref="DrawingCaptureRequest.ViewId"/>) or a sheet region. Read-only — nothing in
    /// Tekla changes. The live backend copies the pixels of the drawing editor's own window
    /// (PrintWindow, never a screen copy) and locates the sheet on them
    /// (<c>TeklaMcp.Core.Rendering.SheetLocator</c>); when the sheet cannot be located it returns
    /// the whole editor window with <see cref="DrawingCaptureResult.Scope"/> = "visible" and says
    /// so. No open drawing, a minimized or covered editor, or an unknown view fail with a
    /// <see cref="DrawingCaptureResult.Message"/>. The mock backend returns a labelled stand-in
    /// (<see cref="DrawingCaptureResult.Source"/>). Throws only when Tekla cannot be reached.
    /// </summary>
    DrawingCaptureResult CaptureDrawing(DrawingCaptureRequest request);

    // -- Mutations (create / modify / delete) ---------------------------------------------
    //
    // ALL mutations honor preview-by-default: when apply == false NOTHING is written, but the
    // plan + counts are returned. Implementations stamp created/modified objects with a
    // "MCP_ORIGIN" UDA for traceability, and should cap batch sizes for safety.

    /// <summary>Create one or more parts (beams/columns/plates) from specs. Preview unless apply.</summary>
    WriteResult CreateParts(IReadOnlyList<PartSpec> specs, bool apply);

    /// <summary>Modify existing parts (properties, endpoints, handle swap) by GUID. Preview unless apply.</summary>
    WriteResult ModifyParts(IReadOnlyList<PartModification> modifications, bool apply);

    /// <summary>Delete objects matching a query. Preview unless apply. Capped by <paramref name="limit"/>.</summary>
    WriteResult DeleteObjects(ObjectQuery query, bool apply, int? limit = null);

    /// <summary>List connections/components attached to a part. Empty if the part is not found.</summary>
    IReadOnlyList<ComponentInfo> GetConnections(string partGuid, bool includeChildren = true);

    /// <summary>Fill child counts and types for the returned page of components. Unreadable children stay unknown.</summary>
    void ReadConnectionChildren(IReadOnlyList<ComponentInfo> components);

    /// <summary>
    /// Create one or more connections. Preview unless apply; implementations commit geometry
    /// once before inserting components so newly-created parts can be addressed reliably.
    /// A spec with <see cref="ConnectionSpec.ReplaceExisting"/> first deletes the components
    /// already attached to that primary/secondary pair — Tekla rejects a second connection on
    /// an existing pair, so a node-type swap is a delete + insert.
    /// </summary>
    WriteResult CreateConnections(IReadOnlyList<ConnectionSpec> specs, bool apply);

    /// <summary>
    /// Change orientation/attributes of EXISTING connections addressed by GUID (or integer ID).
    /// Preview unless apply. Implementations must work around Tekla's auto-direction quirk:
    /// a written <c>UpVector</c> only persists under <c>AUTODIR_NA</c>, so setting
    /// <see cref="ConnectionModification.UpVector"/> switches the mode unless the caller asked
    /// for a specific <see cref="ConnectionModification.AutoDirection"/>.
    /// </summary>
    WriteResult ModifyConnections(IReadOnlyList<ConnectionModification> modifications, bool apply);

    /// <summary>
    /// Insert plugins / custom / system components with an ordered input list (objects, points,
    /// point pairs, polygons) and attributes. Preview unless <paramref name="apply"/>. After the
    /// commit every created component is read back with its children (<see
    /// cref="ComponentInfo.ChildCount"/>) — the only evidence that a plugin's Run did anything.
    /// Specs must pass <see cref="ComponentSpecs.Validate"/>.
    /// </summary>
    WriteResult CreateComponents(IReadOnlyList<ComponentSpec> specs, bool apply);

    // -- Fasteners (bolts & welds; issues #25 §5, #48 §2, #60 B1) ---------------------------

    /// <summary>Read bolt groups and welds attached to specified parts or current UI selection.</summary>
    FastenerListResult GetFasteners(
        IReadOnlyList<string>? partGuids,
        bool useSelection,
        bool includeBolts,
        bool includeWelds,
        int limit);

    /// <summary>Create one <c>BoltArray</c>. Preview unless <paramref name="apply"/>.</summary>
    FastenerWriteResult CreateBoltGroup(BoltGroupSpec spec, bool apply);

    /// <summary>Modify an existing <c>BoltArray</c> (replacing dx/dy arrays cleanly). Preview unless <paramref name="apply"/>.</summary>
    FastenerWriteResult ModifyBoltGroup(BoltGroupModification modification, bool apply);

    /// <summary>Create one <c>Weld</c>. Preview unless <paramref name="apply"/>.</summary>
    FastenerWriteResult CreateWeld(WeldSpec spec, bool apply);

    /// <summary>Modify an existing <c>Weld</c>. Preview unless <paramref name="apply"/>.</summary>
    FastenerWriteResult ModifyWeld(WeldModification modification, bool apply);

    // -- Drawings ---------------------------------------------------------------------------

    /// <summary>Probe the Drawing API and return the currently active drawing, if any.</summary>
    DrawingStatusInfo GetDrawingStatus(IReadOnlyList<string>? udaNames = null);

    /// <summary>List/filter drawing-list rows. Empty result means no matches.</summary>
    IReadOnlyList<DrawingInfo> FindDrawings(DrawingQuery query, int? limit = null);

    /// <summary>Return a bounded page of model identifiers represented by one drawing.</summary>
    DrawingModelObjectResult GetDrawingModelObjects(
        string keyOrMark,
        int offset = 0,
        int limit = 500);

    /// <summary>
    /// Return active sheet geometry and configured layout size in paper millimetres.
    /// When no drawing is active, <see cref="DrawingSheetInfo.Available"/> is false.
    /// </summary>
    DrawingSheetInfo GetDrawingSheet();

    /// <summary>List views on the active drawing sheet. Requires an active drawing.</summary>
    IReadOnlyList<DrawingViewInfo> GetDrawingViews();

    /// <summary>List/filter objects in the active drawing or current drawing selection.</summary>
    IReadOnlyList<DrawingObjectInfo> FindDrawingObjects(DrawingObjectQuery query, int? limit = null);

    /// <summary>Select matching objects in the active drawing editor.</summary>
    DrawingSelectionResult SelectDrawingObjects(DrawingObjectQuery query, int? limit = null);

    /// <summary>Open a drawing by exact MCP key or unambiguous exact mark. Preview unless apply.</summary>
    DrawingWriteResult OpenDrawing(string keyOrMark, bool showDrawing, bool apply);

    /// <summary>Close the active drawing, optionally saving it. Preview unless apply.</summary>
    DrawingWriteResult CloseActiveDrawing(bool save, bool apply);

    /// <summary>Save the active drawing. Preview unless apply.</summary>
    DrawingWriteResult SaveActiveDrawing(bool apply);

    /// <summary>Create assembly/single-part/cast-unit/GA drawings. Preview unless apply.</summary>
    DrawingWriteResult CreateDrawings(IReadOnlyList<DrawingSpec> specs, bool apply);

    /// <summary>Create drawings using a saved Tekla AutoDrawing rule. Preview unless apply.</summary>
    DrawingWriteResult CreateDrawingsFromRule(
        string ruleFile,
        IReadOnlyList<string> modelGuids,
        bool apply);

    /// <summary>Modify drawing-list metadata/flags for matched drawings. Preview unless apply.</summary>
    DrawingWriteResult ModifyDrawings(
        DrawingQuery query,
        DrawingModification modification,
        bool apply,
        int? limit = null);

    /// <summary>
    /// Run a drawing-list operation: delete, issue, unissue, update, place_views, or print.
    /// Preview unless apply.
    /// </summary>
    DrawingWriteResult OperateDrawings(
        DrawingQuery query,
        string operation,
        DrawingPrintOptions? printOptions,
        bool apply,
        int? limit = null);

    /// <summary>Create orthogonal/3D views on the active drawing. Preview unless apply.</summary>
    DrawingWriteResult CreateDrawingViews(IReadOnlyList<DrawingViewSpec> specs, bool apply);

    /// <summary>Modify active-drawing views by their current zero-based indices. Preview unless apply.</summary>
    DrawingWriteResult ModifyDrawingViews(
        IReadOnlyList<DrawingViewModification> modifications,
        bool apply);

    /// <summary>Create annotations/graphics/dimensions/marks in the active drawing. Preview unless apply.</summary>
    DrawingWriteResult CreateDrawingObjects(IReadOnlyList<DrawingObjectSpec> specs, bool apply);

    /// <summary>Modify/move/hide/show/delete active-drawing objects. Preview unless apply.</summary>
    DrawingWriteResult ModifyDrawingObjects(
        DrawingObjectQuery query,
        DrawingObjectModification modification,
        bool apply,
        int? limit = null);

    /// <summary>Merge or split matched drawing marks. Preview unless apply.</summary>
    DrawingWriteResult OperateDrawingMarks(
        DrawingObjectQuery query,
        string operation,
        bool apply,
        int? limit = null);

    /// <summary>Transform points between model, view and sheet coordinates for one active-drawing view (issue #60 B4).</summary>
    DrawingPointTransformResult TransformDrawingPoints(DrawingPointTransformRequest request);

    /// <summary>Read a view-local bill of materials (parts, weights, phase, bolts, welds) without scanning the model (issue #60 B3).</summary>
    DrawingViewBomResult GetDrawingViewBom(DrawingViewBomRequest request);

    // -- Instances (issues #53, #20) ---------------------------------------------------------

    /// <summary>List running Tekla Structures processes and published channels (issue #53).</summary>
    TeklaInstanceListResult ListInstances();

    /// <summary>
    /// Switch this server's bound Tekla instance by PID or channel name (Tekla 2021–2023 named pipes;
    /// returns an honest refusal on Trimble.Remoting 2024+ builds).
    /// </summary>
    SelectInstanceResult SelectInstance(int? pid, string? channel, string? expectedModelPath);

    // -- Reinforcement (issue #51) -----------------------------------------------------------

    RebarListResult GetRebars(IReadOnlyList<string>? partGuids, bool useSelection, int limit);
    RebarScheduleResult GetRebarSchedule(ObjectQuery query, IReadOnlyList<string>? partGuids, bool groupByName, bool groupByClass, int limit);
    RebarWriteResult CreateRebarGroup(RebarGroupSpec spec, bool apply);
    RebarWriteResult CreateRebarMesh(RebarMeshSpec spec, bool apply);
    RebarWriteResult ModifyRebars(IReadOnlyList<RebarModification> mods, bool apply);

    // -- GA view attributes & filters (issue #29) --------------------------------------------

    ViewAttributesInfo GetViewAttributes(string name);
    ViewAttributesSaveResult SaveViewAttributes(ViewAttributesSaveRequest request, bool apply);

    // -- Components, references, IDs, base points (issue #25 §1/§3/§4, #54) ------------------

    ComponentInspectResult InspectComponent(string guid, IReadOnlyList<string>? attributeNames, int childOffset, int childLimit);
    ComponentModifyResult ModifyComponent(string guid, string? attributesFile, IReadOnlyList<ComponentAttributeSpec>? attributes, bool apply);
    ReferenceModelInventoryResult ListReferenceModels(int limit);
    IdResolutionResult ResolveIds(IReadOnlyList<int> ids);
    BasePointListResult ListBasePoints();
    ReferenceConvertResult ConvertReferenceObjects(ReferenceConvertRequest request, bool apply);

    // -- Wireframe & Organizer XML (issues #48 §6, #24 Stage 1) ------------------------------

    WireframeExportResult ExportWireframe(WireframeExportRequest request, bool apply);
    TeklaMcp.Core.Organizer.OrganizerTemplateInfo ReadOrganizerTemplate(string path);
    TeklaMcp.Core.Organizer.OrganizerCategoryTreeResult ReadOrganizerCategory(string path);
    TeklaMcp.Core.Organizer.OrganizerAnalysisResult AnalyzeOrganizerScope(TeklaMcp.Core.Organizer.OrganizerAnalysisRequest request);

    // -- Script escape hatch ----------------------------------------------------------------

    /// <summary>
    /// Validate, compile and (real backend only) execute an agent-authored C# script against
    /// the model, for capabilities no dedicated tool covers yet. Never throws — every failure
    /// (policy violation, compile error, runtime exception, timeout) is reported inside
    /// <see cref="ScriptResult"/>. The safety policy (read-only unless
    /// <paramref name="allowMutations"/>, no file/network/process/reflection access, bounded
    /// execution deadline with best-effort abort) is enforced by the implementation; the mock backend validates and compiles
    /// but never executes (<see cref="ScriptResult.Executed"/> stays false).
    /// <paramref name="compileOnly"/> runs policy + compilation on either backend without
    /// connecting to or executing against the live model; mutation syntax may be allowed so
    /// the exact source can be checked before user approval.
    /// </summary>
    ScriptResult ExecuteScript(
        string code,
        bool allowMutations = false,
        int timeoutSeconds = 60,
        bool compileOnly = false);
}
