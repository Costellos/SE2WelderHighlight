using System.Reflection;
using HarmonyLib;
using Keen.Game2.Client.GameSystems.UI3D;
using Keen.Game2.Simulation.GameSystems.BlockPlacement;
using Keen.Game2.Simulation.GameSystems.BlockPlacement.Projections;
using Keen.Game2.Simulation.GameSystems.Ownership;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.Tools;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Physics.Queries;
using SE2Core;

namespace SE2WelderHighlight.Game;

/// <summary>
/// Features and game hooks. All on the CLIENT session, so they work on someone else's server too.
///
/// 1. "Welder obstruction" - the welder's UI component reports an obstruction
///    (IntegrityToolUIComponent.OnProjectionMaterializationFailed / OnAreaOccupiedFailure). We then
///    re-run the game's own placement check for the welder's target projected block(s) on the client
///    (GridProjectionsSessionComponent.CanMaterializeBlock), with capture switched on.
/// 2. "Capture obstructions" - postfix on BlockPlacementTester.CanBlockBePlaced: while capture is on
///    and the check failed on collision, repeat its physics query and record what it hit.
/// 3. "Draw highlights" - postfix on UI3DSessionComponent.UpdateTransform (the per-frame window in
///    which world-space outlines may be submitted) draws every live highlight.
/// </summary>
[FeatureDeclarations]
internal static class Hooks
{
    public static Feature Draw = null!, Capture = null!, Welder = null!;

    private const string ToolUI = "Keen.Game2.Client.WorldObjects.Tools.IntegrityToolUIComponent";

    // Private members of the welder UI component (checked up front; a rename turns the feature off).
    private static FieldInfo? _currentUIData, _areaDetector, _projections;
    private static PropertyInfo? _owner;
    private static FieldInfo? _uiCurrentBlock, _uiProjection, _uiProjectionChild;

    public static void Declare()
    {
        Draw = Feature.Define("Draw highlights", f =>
        {
            f.Postfix(typeof(UI3DSessionComponent), nameof(UI3DSessionComponent.UpdateTransform), typeof(Hooks), nameof(UpdateTransformPostfix));
        });

        Capture = Feature.Define("Capture obstructions", f =>
        {
            f.Postfix(typeof(BlockPlacementTester), nameof(BlockPlacementTester.CanBlockBePlaced), typeof(Hooks), nameof(CanBlockBePlacedPostfix));
        });

        Welder = Feature.Define("Welder obstruction", f =>
        {
            f.Postfix(ToolUI, "OnProjectionMaterializationFailed", typeof(Hooks), nameof(ProjectionFailedPostfix));
            f.Postfix(ToolUI, "OnAreaOccupiedFailure", typeof(Hooks), nameof(AreaOccupiedPostfix));
            _currentUIData = f.NeedField(ToolUI, "_currentUIData");
            _areaDetector = f.NeedField(ToolUI, "_areaDetector");
            _projections = f.NeedField(ToolUI, "_projections");
            _owner = f.NeedProperty(ToolUI, "Owner");
            const string uiData = ToolUI + "+UIData";
            _uiCurrentBlock = f.NeedField(uiData, "CurrentBlock");
            _uiProjection = f.NeedField(uiData, "Projection");
            _uiProjectionChild = f.NeedField(uiData, "ProjectionChild");
        }, Draw, Capture);
    }

    /// <summary>Engine thread, 1 Hz.</summary>
    public static void Tick()
    {
        Settings.Poll();
        // A different world (or the menu): old outlines would draw at stale coordinates.
        if (!ReferenceEquals(Sessions.Client, _lastClient))
        {
            _lastClient = Sessions.Client;
            Highlights.Clear();
        }
    }

    private static Session? _lastClient;

    // ---------------------------------------------------------------- 1. welder reports

    /// <summary>Projected block(s) could not be built.</summary>
    private static void ProjectionFailedPostfix(object __instance, BuildResultEnum reason) => Welder.Run(() =>
    {
        if (!Settings.Current.Enabled)
            return;
        if ((reason & (BuildResultEnum.FailedOccupiedCollision | BuildResultEnum.FailedOccupiedGridCells)) == 0)
            return; // PCU, ownership, mount points...: not an obstruction
        // The welder keeps reporting while held on an obstruction; highlights last seconds, so
        // re-testing about once a second is plenty and keeps the cost down.
        if (DateTime.UtcNow - _lastRetest < TimeSpan.FromSeconds(1))
            return;
        _lastRetest = DateTime.UtcNow;

        var projections = _projections!.GetValue(__instance) as GridProjectionsSessionComponent;
        if (projections == null)
            return;
        IdentityId owner = (IdentityId)_owner!.GetValue(__instance)!;
        int found = 0, tested = 0;
        var budget = System.Diagnostics.Stopwatch.StartNew();

        if (_areaDetector!.GetValue(__instance) is AreaIntegrityToolEntityDetectorComponent area)
        {
            // Area welder: every projected block inside its sphere.
            foreach (var (projectionEntity, blocks) in area.AreaProjections)
            {
                var aabb = projectionEntity.TryGet<GridProjectionAABBComponent>();
                var source = projectionEntity.TryGet<ProjectionSourceComponent>();
                if (aabb == null || source == null)
                    continue;
                foreach (var (position, _) in blocks)
                {
                    // Bounded work on the engine thread: at most N blocks or ~4 ms per report.
                    if (tested >= MaxTestsPerReport || budget.ElapsedMilliseconds > 4)
                        break;
                    var child = aabb.TryGetBlockAt(0, position);
                    if (!child.HasValue)
                        continue;
                    tested++;
                    found += TestProjectedBlock(projections, source, child.Value, owner);
                }
            }
        }
        else
        {
            // Hand welder: the projected block it is aimed at.
            object? data = _currentUIData!.GetValue(__instance);
            if (data != null && _uiProjection!.GetValue(data) is Component preview)
            {
                var source = preview.Entity.TryGet<ProjectionSourceComponent>();
                var child = (ProjectionSourceComponent.ChildRef)_uiProjectionChild!.GetValue(data)!;
                if (source != null)
                {
                    tested++;
                    found += TestProjectedBlock(projections, source, child, owner);
                }
            }
        }
        LogReport($"Welder: build blocked ({reason}); re-tested {tested} projected block(s), {found} obstruction(s) found");
    });

    /// <summary>Repairing a damaged block failed: something overlaps its broken part.</summary>
    private static void AreaOccupiedPostfix(object __instance) => Welder.Run(() =>
    {
        if (!Settings.Current.Enabled)
            return;
        if (DateTime.UtcNow - _lastRepairTest < TimeSpan.FromSeconds(1))
            return;
        _lastRepairTest = DateTime.UtcNow;
        object? data = _currentUIData!.GetValue(__instance);
        if (data == null || _uiCurrentBlock!.GetValue(data) is not CubeBlockComponent block)
        {
            // The area welder does not expose which block it was repairing.
            LogReport("Welder: repair blocked, but no target block is known (area welder repair is not highlighted yet)");
            return;
        }
        int found = Obstructions.FromBlock(Sessions.Client, block);
        LogReport($"Welder: repair blocked on {block.Definition?.UIData?.Name}; {found} obstruction(s) found");
    });

    private const int MaxTestsPerReport = 32;
    private static DateTime _lastRetest, _lastRepairTest;

    private static int TestProjectedBlock(GridProjectionsSessionComponent projections, ProjectionSourceComponent source, ProjectionSourceComponent.ChildRef child, IdentityId owner)
    {
        if (source.TryGetOB(child) == null)
            return 0; // already built or removed (the game makes the same check first)
        Obstructions.BeginCapture();
        try
        {
            projections.CanMaterializeBlock(source, child, owner);
        }
        finally
        {
            Obstructions.EndCapture();
        }
        return Obstructions.LastCaptureCount;
    }

    // ---------------------------------------------------------------- 2. capture

    private static void CanBlockBePlacedPostfix(Session session, ColliderQueryArgs collisionTest, bool allowVoxels, ref CubeGridComponent? possibleGridMerge, Entity? targetGrid, BuildResultEnum __result)
    {
        // Hot path: the block placer calls this every frame. Only our own re-test captures.
        if (!Obstructions.Capturing || (__result & BuildResultEnum.FailedOccupiedCollision) == 0)
            return;
        // possibleGridMerge is an out parameter of the target: Harmony hands it over by ref.
        CubeGridComponent? merge = possibleGridMerge;
        Capture.Run(() => Obstructions.FromCollisionTest(session, collisionTest, targetGrid, allowVoxels, merge));
    }

    // ---------------------------------------------------------------- 3. draw

    private static readonly List<(HighlightBox Box, HighlightKind Kind)> DrawList = new();

    private static void UpdateTransformPostfix(UI3DSessionComponent __instance) => Draw.Run(() =>
    {
        Highlights.Snapshot(DrawList);
        if (DrawList.Count == 0)
            return;
        var s = Settings.Current;
        var obstructing = ToColor(s.ObstructingColor);
        var obstructed = ToColor(s.ObstructedColor);
        if (!s.Enabled)
            return;
        foreach (var (box, kind) in DrawList)
        {
            var obb = new OrientedBoundingBoxD(box.Center, box.HalfExtents, box.Rotation);
            // Same look as the game's block placer outline (BlockPlacer.def: thickness 2, near 5 m,
            // far 30 m, far scale 0.6, corner length 15%).
            float thickness = __instance.ScaleThickness(2f * s.ThicknessScale, box.Center, 5f, 30f, 0.6f);
            __instance.DrawHighlightOutline(obb, kind == HighlightKind.Obstructed ? obstructed : obstructing, thickness, 0.15f);
        }
    });

    private static ColorSRGB ToColor(string hex)
    {
        var (r, g, b, a) = Settings.ParseColor(hex);
        return new ColorSRGB(r, g, b, a);
    }

    // ---------------------------------------------------------------- misc

    private static DateTime _lastReportLog;
    private static void LogReport(string line)
    {
        // The welder can report every tick while held on an obstruction: log at most every 2 s.
        if (DateTime.UtcNow - _lastReportLog < TimeSpan.FromSeconds(2))
            return;
        _lastReportLog = DateTime.UtcNow;
        Log.Write(line);
    }
}
