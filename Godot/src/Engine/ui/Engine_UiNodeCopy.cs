using Godot;

namespace Refii.Ui;

/// <summary>
/// A copy of a tree of UI art, equal to <c>Duplicate()</c>'s, that never waits for the render thread:
/// what makes opening a menu page cheap, as a page copies hundreds of meshes on the frame it opens.
/// </summary>
/// <remarks>
/// <c>Duplicate()</c> lists each node's properties, and a mesh's list asks the RenderingServer for its
/// instance shader parameters, one wait on the render thread per mesh. On a phone that was 370 to 900 ms
/// for one page of the pause menu, all on one frame. Here the properties are known from the node's class
/// and read from the node itself.
///
/// Only the two classes nearly all UI art is made of are copied this way. Any other node (a camera, a
/// light, one with a script or blend shapes) is left to <c>Duplicate()</c>, with everything under it.
/// Instance shader parameters and signal connections are not copied: UI art has neither, and asking
/// for the parameters is the wait this avoids.
/// </remarks>
internal static class Engine_UiNodeCopy
{
    /// <summary>
    /// A copy of <paramref name="source"/> and everything under it, sharing its meshes and materials as
    /// <c>Duplicate()</c> does, outside the tree and with no owner.
    /// </summary>
    public static Node3D Copy(Node3D source)
    {
        if (!Copyable(source)) return (Node3D)source.Duplicate();

        Node3D copy;
        if (source is MeshInstance3D mesh)
        {
            var meshCopy = new MeshInstance3D();
            CopyMesh(mesh, meshCopy);
            copy = meshCopy;
        }
        else
        {
            copy = new Node3D();
        }

        CopyNode(source, copy);
        for (int i = 0, count = source.GetChildCount(); i < count; i++)
        {
            Node child = source.GetChild(i);
            copy.AddChild(child is Node3D spatial ? Copy(spatial) : child.Duplicate());
        }

        return copy;
    }

    /// <summary>
    /// Whether this class knows every property the node can hold. The exact type, since a derived class
    /// has more of them, and no script, whose properties are its own.
    /// </summary>
    internal static bool Copyable(Node3D node) =>
        (node.GetType() == typeof(Node3D) ||
            (node.GetType() == typeof(MeshInstance3D) && ((MeshInstance3D)node).GetBlendShapeCount() == 0)) &&
        node.GetScript().VariantType == Variant.Type.Nil;

    /// <summary>
    /// What every node stores, and every 3D node. Each is written only where it differs from a new node's:
    /// almost none do, and a write costs more than the comparison.
    /// </summary>
    private static void CopyNode(Node3D from, Node3D to)
    {
        // Art outside a tree can be nameless, and the engine reports an empty name given to a node.
        if (from.Name is { IsEmpty: false } name) to.Name = name;
        if (from.ProcessMode != Node.ProcessModeEnum.Inherit) to.ProcessMode = from.ProcessMode;
        if (from.ProcessPriority != 0) to.ProcessPriority = from.ProcessPriority;
        if (from.ProcessPhysicsPriority != 0) to.ProcessPhysicsPriority = from.ProcessPhysicsPriority;
        if (from.ProcessThreadGroup != Node.ProcessThreadGroupEnum.Inherit) to.ProcessThreadGroup = from.ProcessThreadGroup;
        if (from.ProcessThreadGroupOrder != 0) to.ProcessThreadGroupOrder = from.ProcessThreadGroupOrder;
        if (from.ProcessThreadMessages != 0) to.ProcessThreadMessages = from.ProcessThreadMessages;
        if (from.PhysicsInterpolationMode != Node.PhysicsInterpolationModeEnum.Inherit)
            to.PhysicsInterpolationMode = from.PhysicsInterpolationMode;
        if (from.AutoTranslateMode != Node.AutoTranslateModeEnum.Inherit) to.AutoTranslateMode = from.AutoTranslateMode;
        if (from.EditorDescription is { Length: > 0 } description) to.EditorDescription = description;
        if (from.UniqueNameInOwner) to.UniqueNameInOwner = true;

        if (from.RotationEditMode != Node3D.RotationEditModeEnum.Euler) to.RotationEditMode = from.RotationEditMode;
        if (from.RotationOrder != EulerOrder.Yxz) to.RotationOrder = from.RotationOrder;
        Transform3D transform = from.Transform;
        if (transform != Transform3D.Identity) to.Transform = transform;
        if (from.TopLevel) to.TopLevel = true;
        if (!from.Visible) to.Visible = false;
        if (from.VisibilityParent is { IsEmpty: false } parent) to.VisibilityParent = parent;

        CopyMetadata(from, to);
        foreach (StringName group in from.GetGroups()) to.AddToGroup(group);
    }

    /// <summary>
    /// The node's metadata. The names UI art is built with are asked for one by one and the node's own list
    /// is read only when it holds another: every name read from a list is a new object for the collector,
    /// and with some eight on each of a page's nodes that was half the time of copying one.
    /// </summary>
    private static void CopyMetadata(Node from, Node to)
    {
        Godot.Collections.Array<StringName> held = from.GetMetaList();
        int left = held.Count;
        CopyKnown(from, to, Engine_UiSceneBuilder.Metas, ref left);
        CopyKnown(from, to, Engine_UiElementBasis.Metas, ref left);
        if (left == 0) return;
        foreach (StringName meta in held)
            if (!to.HasMeta(meta)) to.SetMeta(meta, Unshared(from.GetMeta(meta)));
    }

    /// <summary>Copies those of <paramref name="names"/> the node holds, until none of its metadata is <paramref name="left"/>.</summary>
    private static void CopyKnown(Node from, Node to, System.ReadOnlySpan<StringName> names, ref int left)
    {
        for (int i = 0; i < names.Length && left > 0; i++)
        {
            if (!from.HasMeta(names[i])) continue;
            to.SetMeta(names[i], Unshared(from.GetMeta(names[i])));
            left--;
        }
    }

    /// <summary>A metadata value as <c>Duplicate()</c> gives it: an array or dictionary of the copy's own.</summary>
    private static Variant Unshared(Variant value) => value.VariantType switch
    {
        Variant.Type.Array => value.AsGodotArray().Duplicate(true),
        Variant.Type.Dictionary => value.AsGodotDictionary().Duplicate(true),
        _ => value,
    };

    /// <summary>What a mesh stores beyond a 3D node, again only where it differs from a new mesh's.</summary>
    private static void CopyMesh(MeshInstance3D from, MeshInstance3D to)
    {
        if (from.Mesh is { } mesh) to.Mesh = mesh;

        // The path to a skeleton says nothing on a mesh with no skin, and reading it makes an object each time.
        if (from.Skin is { } skin)
        {
            to.Skin = skin;
            to.Skeleton = from.Skeleton;
        }

        for (int i = 0, count = from.GetSurfaceOverrideMaterialCount(); i < count; i++)
            if (from.GetSurfaceOverrideMaterial(i) is { } surface) to.SetSurfaceOverrideMaterial(i, surface);

        if (from.Layers != 1) to.Layers = from.Layers;
        if (from.SortingOffset != 0f) to.SortingOffset = from.SortingOffset;
        if (!from.SortingUseAabbCenter) to.SortingUseAabbCenter = false;

        if (from.MaterialOverride is { } material) to.MaterialOverride = material;
        if (from.MaterialOverlay is { } overlay) to.MaterialOverlay = overlay;
        if (from.Transparency != 0f) to.Transparency = from.Transparency;
        if (from.CastShadow != GeometryInstance3D.ShadowCastingSetting.On) to.CastShadow = from.CastShadow;
        if (from.ExtraCullMargin != 0f) to.ExtraCullMargin = from.ExtraCullMargin;
        Aabb bounds = from.CustomAabb;
        if (bounds != default) to.CustomAabb = bounds;
        if (from.LodBias != 1f) to.LodBias = from.LodBias;
        if (from.IgnoreOcclusionCulling) to.IgnoreOcclusionCulling = true;
        if (from.GIMode != GeometryInstance3D.GIModeEnum.Static) to.GIMode = from.GIMode;
        if (from.GILightmapTexelScale != 1f) to.GILightmapTexelScale = from.GILightmapTexelScale;
        if (from.GILightmapScale != GeometryInstance3D.LightmapScale.Scale1X) to.GILightmapScale = from.GILightmapScale;
        if (from.VisibilityRangeBegin != 0f) to.VisibilityRangeBegin = from.VisibilityRangeBegin;
        if (from.VisibilityRangeBeginMargin != 0f) to.VisibilityRangeBeginMargin = from.VisibilityRangeBeginMargin;
        if (from.VisibilityRangeEnd != 0f) to.VisibilityRangeEnd = from.VisibilityRangeEnd;
        if (from.VisibilityRangeEndMargin != 0f) to.VisibilityRangeEndMargin = from.VisibilityRangeEndMargin;
        if (from.VisibilityRangeFadeMode != GeometryInstance3D.VisibilityRangeFadeModeEnum.Disabled)
            to.VisibilityRangeFadeMode = from.VisibilityRangeFadeMode;
    }
}
