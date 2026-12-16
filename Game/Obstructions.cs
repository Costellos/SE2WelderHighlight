using System.Runtime.CompilerServices;
using Keen.Game2.Simulation.GameSystems.BlockPlacement.Projections;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.Physicss;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.Core.Game.Systems;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.DCS.Components;
using Keen.VRage.DCS.CoreData;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Library.Memory;
using Keen.VRage.Physics;
using Keen.VRage.Physics.Colliders;
using Keen.VRage.Physics.Queries;
using Keen.VRage.Voxels.Components;
using Keen.Game2.Simulation.Utils;
using SE2Core;

namespace SE2WelderHighlight.Game;

/// <summary>
/// Turns a failed obstruction check into highlights: the blocked block ("obstructed") and every
/// body in its way ("obstructing"). Runs inside game hooks on the client session.
/// </summary>
internal static class Obstructions
{
    [ThreadStatic] private static bool _capturing;
    [ThreadStatic] private static int _captureCount;

    public static bool Capturing => _capturing;
    public static int LastCaptureCount => _captureCount;

    public static void BeginCapture()
    {
        _capturing = true;
        _captureCount = 0;
    }

    public static void EndCapture() => _capturing = false;

    /// <summary>
    /// Called from the CanBlockBePlaced postfix while capturing: repeats the game's physics query
    /// with the same collider and settings, and records what it hit.
    /// </summary>
    public static void FromCollisionTest(Session session, in ColliderQueryArgs args, Entity? targetGrid, bool allowVoxels, CubeGridComponent? possibleGridMerge)
    {
        var physics = session.SessionComponents.Single<IPhysics>();
        if (physics == null || args.Collider == null)
            return;

        // The block that cannot be placed: the test collider's bounds at the test transform.
        BoundingBox local = args.Collider.GetBoundingBox(Quaternion.Identity);
        var obstructed = new OrientedBoundingBoxD((BoundingBoxD)local, (MatrixD)args.Transform);
        Highlights.Add(BoxKey(obstructed), ToBox(obstructed), HighlightKind.Obstructed);

        var projections = session.SessionComponents.Single<GridProjectionsSessionComponent>();
        using var buffer = Keen.VRage.Library.Memory.Buffer.Inline16<NearestQueryHit>("WelderHighlight");
        physics.QueryCollider(buffer, in args, targetGrid != null ? CollisionPreset.Default : CollisionPreset.Bodies);
        foreach (NearestQueryHit hit in buffer)
        {
            // Mirrors the hit loop of BlockPlacementTester.CanBlockBePlaced (4.1.1.97), so only what
            // the game itself counted as an obstruction is outlined.
            DEntityContext body = (session.Scene, hit.Body);
            if (body.Has<StagingTag>())
                continue;
            if (VoxelStorageComponentBase.IsEntityVoxel(body))
            {
                // Terrain blocks the build only when voxels aren't allowed; a planet has no useful
                // outline, so count it for the log but draw nothing.
                if (!allowVoxels)
                    _captureCount++;
                continue;
            }
            CubeGridComponent? grid = Entity.TryGetFromDataEntity(body)?.TryGet<CubeGridComponent>();
            if (grid != null)
            {
                if (targetGrid != null && (hit.Body == targetGrid.DEntity
                    || (projections != null && projections.AllProjections(grid).Any(p => p.DEntity == targetGrid.DEntity))))
                {
                    // The target grid (or a grid of its projection): only its moving subparts block.
                    if (IsSubpartHit(grid, hit.SubCollider))
                        AddHit(body, hit.SubCollider);
                    continue;
                }
                if (grid == possibleGridMerge)
                    continue; // the new block would merge with this grid, not collide
            }
            AddHit(body, hit.SubCollider);
        }
    }

    private static bool IsSubpartHit(CubeGridComponent grid, SubColliderKey subCollider)
    {
        var physics = grid.Entity.TryGet<GridPhysicsComponent>();
        if (physics?.TryGetEntityFromSubCollider(subCollider)?.TryGet("IBlockPhysicsColliderProvider") is not IBlockPhysicsColliderProvider provider)
            return false;
        SubColliderKey? key = physics.TryGetBlockSubColliderKey(subCollider);
        return key.HasValue && provider.IsSubpart(key.Value);
    }

    /// <summary>
    /// A damaged block could not be repaired: outline it, and query its volume for other bodies.
    /// </summary>
    public static int FromBlock(Session? session, CubeBlockComponent block)
    {
        var physics = session?.SessionComponents.Single<IPhysics>();
        OrientedBoundingBoxD? found = BoundingBoxData.TryGetWorldOriented(block.Entity.Data);
        if (physics == null || found == null)
            return 0;
        OrientedBoundingBoxD obb = found.Value;
        Highlights.Add(EntityKey(block.Entity), ToBox(obb), HighlightKind.Obstructed);

        _captureCount = 0;
        // Slightly smaller than the block so touching neighbours don't count.
        IPhysicsCollider collider = physics.AllocateCollider(new BoxColliderArgs((Vector3)(obb.HalfExtent * 0.9)));
        try
        {
            var args = new ColliderQueryArgs(new WorldTransform(obb.Center, obb.Orientation), collider, 0f);
            using var buffer = Keen.VRage.Library.Memory.Buffer.Inline16<NearestQueryHit>("WelderHighlight");
            physics.QueryCollider(buffer, in args, CollisionPreset.Bodies);
            foreach (NearestQueryHit hit in buffer)
            {
                DEntityContext body = (session!.Scene, hit.Body);
                if (body.Has<StagingTag>() || VoxelStorageComponentBase.IsEntityVoxel(body))
                    continue;
                if (Entity.TryGetFromDataEntity(body)?.TryGet<CubeGridComponent>() == block.Grid)
                    continue; // the block's own grid
                AddHit(body, hit.SubCollider);
            }
        }
        finally
        {
            collider.Dispose();
        }
        return _captureCount;
    }

    private static void AddHit(DEntityContext body, SubColliderKey subCollider)
    {
        Entity? entity = Entity.TryGetFromDataEntity(body);
        // A grid: outline the block that was hit, not the whole ship.
        Entity? target = entity?.TryGet<GridPhysicsComponent>()?.TryGetEntityFromSubCollider(subCollider) ?? entity;
        OrientedBoundingBoxD? obb = target != null
            ? BoundingBoxData.TryGetWorldOriented(target.Data)
            : BoundingBoxData.TryGetWorldOriented(body);
        if (obb == null)
            return;
        long key = target != null ? EntityKey(target) : BoxKey(obb.Value);
        Highlights.Add(key, ToBox(obb.Value), HighlightKind.Obstructing);
        _captureCount++;
    }

    private static HighlightBox ToBox(in OrientedBoundingBoxD obb) => new(obb.Center, obb.HalfExtent, obb.Orientation);

    private static long EntityKey(Entity e) => RuntimeHelpers.GetHashCode(e);

    // Projected blocks have no entity: key them by position (10 cm grid), offset from entity keys.
    private static long BoxKey(in OrientedBoundingBoxD obb)
    {
        long x = (long)Math.Round(obb.Center.X * 10), y = (long)Math.Round(obb.Center.Y * 10), z = (long)Math.Round(obb.Center.Z * 10);
        return (1L << 62) ^ (x * 73856093) ^ (y * 19349663) ^ (z * 83492791);
    }
}
