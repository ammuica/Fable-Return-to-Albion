namespace Refii.Tests;

using System.Collections.Generic;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;
using Refii.Ui;

/// <summary>
/// <see cref="Engine_UiNodeCopy"/> names every property it copies, so these hold it to the engine's own
/// list: a property it misses, or one a later Godot adds, fails here and not on a menu page.
/// </summary>
[TestSuite]
public class UiNodeCopyTests
{
    /// <summary>Not a node's own state: where it came from, what a script adds, and what Duplicate never repeats.</summary>
    private static readonly HashSet<string> NotCopied = new() { "owner", "script", "scene_file_path", "multiplayer" };

    /// <summary>The properties Godot stores for a node, in its own order, as Duplicate would copy them.</summary>
    private static List<(string Name, Variant.Type Type, PropertyHint Hint, string HintString)> Stored(Node node)
    {
        var stored = new List<(string, Variant.Type, PropertyHint, string)>();
        foreach (Godot.Collections.Dictionary property in node.GetPropertyList())
        {
            string name = (string)property["name"];
            if (((long)property["usage"] & (long)PropertyUsageFlags.Storage) == 0 || NotCopied.Contains(name)) continue;
            stored.Add((name, (Variant.Type)(long)property["type"], (PropertyHint)(long)property["hint"], (string)property["hint_string"]));
        }

        return stored;
    }

    /// <summary>A value the property does not start with, or null for one only an object can give.</summary>
    private static Variant? Changed(Node node, string name, Variant.Type type, PropertyHint hint, string hintString)
    {
        Variant now = node.Get(name);
        switch (type)
        {
            case Variant.Type.Bool: return !now.AsBool();
            case Variant.Type.Int when hint == PropertyHint.Enum:
                // "Name:value,Name:value", or names alone numbered from 0: any entry but the one it has.
                string[] entries = hintString.Split(',');
                for (int i = 0; i < entries.Length; i++)
                {
                    string[] parts = entries[i].Split(':');
                    long value = parts.Length > 1 && long.TryParse(parts[1], out long stated) ? stated : i;
                    if (value != now.AsInt64()) return value;
                }

                return null;
            case Variant.Type.Int: return now.AsInt64() == 2 ? 3 : 2;
            case Variant.Type.Float: return now.AsDouble() + 0.25;
            case Variant.Type.String: return "stated";
            case Variant.Type.NodePath: return new NodePath("../Elsewhere");
            case Variant.Type.Transform3D:
                return new Transform3D(new Basis(new Vector3(0, 2, 0), new Vector3(-0.5f, 0, 0), new Vector3(0, 0, 1)), new Vector3(4, 5, 6));
            case Variant.Type.Aabb: return new Aabb(new Vector3(1, 2, 3), new Vector3(4, 5, 6));
            case Variant.Type.Object:
                return name switch
                {
                    "mesh" => new QuadMesh(),
                    "skin" => new Skin(),
                    "material_override" or "material_overlay" => new ShaderMaterial(),
                    _ => (Variant?)null,
                };
            default: return null;
        }
    }

    private static string Value(Variant value) => value.VariantType == Variant.Type.Object
        ? "#" + (value.AsGodotObject()?.GetInstanceId() ?? 0)
        : value.ToString();

    private static void AssertSameState(Node copy, Node expected)
    {
        foreach ((string name, _, _, _) in Stored(expected))
            AssertThat(name + "=" + Value(copy.Get(name))).IsEqual(name + "=" + Value(expected.Get(name)));
    }

    private static void EveryPropertyIsCopied(Node3D node)
    {
        try
        {
            int changed = 0;
            foreach ((string name, Variant.Type type, PropertyHint hint, string hintString) in Stored(node))
            {
                string before = Value(node.Get(name));
                if (Changed(node, name, type, hint, hintString) is not { } value)
                {
                    throw new System.InvalidOperationException($"no test value for '{name}' ({type}): add one, and copy it in Engine_UiNodeCopy");
                }

                node.Set(name, value);
                if (Value(node.Get(name)) != before) changed++;
            }

            // The point of the test: nearly every property really was moved off its default.
            AssertThat(changed).IsGreater(Stored(node).Count - 4);
            AssertThat(Engine_UiNodeCopy.Copyable(node)).IsTrue();
            Node3D copy = Engine_UiNodeCopy.Copy(node);
            Node duplicate = node.Duplicate();
            try
            {
                AssertSameState(copy, duplicate);
                AssertSameState(copy, node);
                AssertThat(copy.Owner).IsNull();
            }
            finally
            {
                copy.Free();
                duplicate.Free();
            }
        }
        finally
        {
            node.Free();
        }
    }

    [TestCase]
    [RequireGodotRuntime]
    public void TestEveryPropertyOfANodeIsCopied() => EveryPropertyIsCopied(new Node3D { Name = "Group" });

    [TestCase]
    [RequireGodotRuntime]
    public void TestEveryPropertyOfAMeshIsCopied() => EveryPropertyIsCopied(new MeshInstance3D { Name = "Quad" });

    [TestCase]
    [RequireGodotRuntime]
    public void TestAnUntouchedNodeIsCopiedAtItsDefaults()
    {
        foreach (Node3D node in new[] { new Node3D(), new MeshInstance3D() })
        {
            Node3D copy = Engine_UiNodeCopy.Copy(node);
            AssertSameState(copy, node);
            copy.Free();
            node.Free();
        }
    }

    [TestCase]
    [RequireGodotRuntime]
    public void TestSurfaceMaterialsMetadataGroupsAndChildrenAreCopied()
    {
        using var surface = new ShaderMaterial();
        var root = new Node3D { Name = "Root" };
        var quad = new MeshInstance3D { Name = "Quad", Mesh = new QuadMesh() };
        quad.SetSurfaceOverrideMaterial(0, surface);
        quad.AddToGroup("ui_art");
        quad.SetMeta("ordinal", 7);
        quad.SetMeta("names", new Godot.Collections.Array { "a", "b" });
        root.AddChild(new Node3D { Name = "First" });
        root.AddChild(quad);
        quad.AddChild(new Node3D { Name = "Under" });
        Node3D copy = Engine_UiNodeCopy.Copy(root);
        try
        {
            AssertThat(copy.GetChildCount()).IsEqual(2);
            AssertThat(copy.GetChild(0).Name.ToString()).IsEqual("First");
            var copied = copy.GetNode<MeshInstance3D>("Quad");
            AssertThat(copied.Mesh).IsSame(quad.Mesh);
            AssertThat(copied.GetSurfaceOverrideMaterial(0)).IsSame(surface);
            AssertThat(copied.IsInGroup("ui_art")).IsTrue();
            AssertThat((int)copied.GetMeta("ordinal")).IsEqual(7);
            AssertThat(copied.HasNode("Under")).IsTrue();

            // An array is the copy's own: a write to it does not reach the art.
            copied.GetMeta("names").AsGodotArray().Add("c");
            AssertThat(quad.GetMeta("names").AsGodotArray().Count).IsEqual(2);
        }
        finally
        {
            copy.Free();
            root.Free();
        }
    }

    /// <summary>
    /// The names the builder writes are asked for directly and any other is found in the node's list, so
    /// a name neither class knows must arrive beside the ones they do.
    /// </summary>
    [TestCase]
    [RequireGodotRuntime]
    public void TestMetadataIsCopiedWhetherOrNotItsNameIsTheBuilders()
    {
        foreach (string[] names in new[]
                 {
                     new[] { "ordinal", "pivot", "text_size", "guest_basis", "authored_alpha" },
                     new[] { "ordinal", "a_mods_own", "opacity" },
                     new[] { "a_mods_own" },
                     System.Array.Empty<string>(),
                 })
        {
            var node = new Node3D();
            for (int i = 0; i < names.Length; i++) node.SetMeta(names[i], i + 1);
            Node3D copy = Engine_UiNodeCopy.Copy(node);
            AssertThat(copy.GetMetaList().Count).IsEqual(names.Length);
            for (int i = 0; i < names.Length; i++) AssertThat((int)copy.GetMeta(names[i])).IsEqual(i + 1);
            copy.Free();
            node.Free();
        }
    }

    [TestCase]
    [RequireGodotRuntime]
    public void TestANodeOfAnotherClassIsLeftToDuplicateWhereItStands()
    {
        var root = new Node3D { Name = "Root" };
        root.AddChild(new MeshInstance3D { Name = "Before" });
        var camera = new Camera3D { Name = "Camera", Fov = 31f };
        camera.AddChild(new Node3D { Name = "Under" });
        root.AddChild(camera);
        root.AddChild(new MeshInstance3D { Name = "After" });
        Node3D copy = Engine_UiNodeCopy.Copy(root);
        try
        {
            AssertThat(Engine_UiNodeCopy.Copyable(camera)).IsFalse();
            AssertThat(copy.GetChild(1).Name.ToString()).IsEqual("Camera");
            AssertThat(copy.GetNode<Camera3D>("Camera").Fov).IsEqual(31f);
            AssertThat(copy.HasNode("Camera/Under")).IsTrue();
            AssertThat(copy.GetChild(2).Name.ToString()).IsEqual("After");
        }
        finally
        {
            copy.Free();
            root.Free();
        }
    }
}
