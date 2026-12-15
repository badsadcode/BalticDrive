using System;
using Godot;

namespace BalticDrive.World;

/// <summary>The one way to hand a mesh's arrays to the engine (D145). In optimised C# a Godot array is garbage as soon as
/// the engine call starts; collected at that moment, it is gone while the engine still reads it, and the game dies. That goes
/// for the arrays themselves and for the empty lists Godot's own C# makes up for the arguments left out: so those are ours,
/// and live for ever.</summary>
public static class MeshArrays
{
    private static readonly Godot.Collections.Array<Godot.Collections.Array> NoShapes = new();
    private static readonly Godot.Collections.Dictionary NoLods = new();

    public static void Add(ArrayMesh mesh, Godot.Collections.Array arrays, Mesh.ArrayFormat flags = 0)
    {
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, NoShapes, NoLods, flags);
        GC.KeepAlive(arrays);
        GC.KeepAlive(mesh);
    }
}
