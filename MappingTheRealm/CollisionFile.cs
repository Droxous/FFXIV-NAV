using MappingTheRealm.Scene;
using FFXIVClientStructs.FFXIV.Common.Component.BGCollision;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System;
using FFXIVClientStructs.FFXIV.Common.Component.BGCollision.Math;
using static MappingTheRealm.Navigation.SceneExtractor;

namespace MappingTheRealm.Navigation;

internal static unsafe class CollisionFile
{
    private static readonly ConcurrentDictionary<string, bool> reported = new();

    public static CollisionModel Load(string path, byte[]? file, InstanceKind kind)
    {
        var mesh = new CollisionModel(kind);
        if (file == null) Report(path, "missing");
        else if (file.Length < sizeof(MeshPCB.FileHeader)) Report(path, "too short");
        else if (!Decode(file, mesh.Parts)) Report(path, "of an unknown version");
        return mesh;
    }

    private static void Report(string path, string problem)
    {
        if (reported.TryAdd(path, true)) Svc.Log.Warning("The collision file {Path} is {Problem}, so its walls and floors are not on the map", path, problem);
    }

    public static void LoadTerrain(string directory, Func<string, byte[]?> read, Dictionary<string, CollisionModel> meshes)
    {
        if (read(directory + "/list.pcb") is not { } index || index.Length < sizeof(ColliderStreamed.FileHeader))
        {
            Report(directory + "/list.pcb", "missing or too short");
            return;
        }
        fixed (byte* bytes = &index[0])
        {
            var header = (ColliderStreamed.FileHeader*)bytes;
            var entries = new ReadOnlySpan<ColliderStreamed.FileEntry>(header + 1, header->NumMeshes);
            foreach (ref readonly var entry in entries)
            {
                string path = $"{directory}/tr{entry.MeshId:d4}.pcb";
                var mesh = Load(path, read(path), InstanceKind.Terrain);
                mesh.Instances.Add(new(0, Matrix4x3.Identity, entry.Bounds, 0, default, default, 0, InstanceOrigin.Terrain));
                meshes[path] = mesh;
            }
        }
    }

    private static bool Decode(byte[] file, List<MeshPart> parts)
    {
        fixed (byte* bytes = &file[0])
        {
            var header = (MeshPCB.FileHeader*)bytes;
            if (header->Version is not (1 or 4)) return false;
            Visit((MeshPCB.FileNode*)(header + 1), parts);
            return true;
        }
    }

    private static void Visit(MeshPCB.FileNode* node, List<MeshPart> parts)
    {
        while (node != null)
        {
            int count = node->NumVertsRaw + node->NumVertsCompressed;
            var triangles = node->Primitives;
            var vertices = new System.Numerics.Vector3[count];
            var faces = new CollisionFace[triangles.Length];
            for (int i = 0; i < vertices.Length; i++)
                vertices[i] = node->Vertex(i);
            for (int i = 0; i < faces.Length; i++)
            {
                ref readonly var face = ref triangles[i];
                faces[i] = new(face.V1, face.V2, face.V3, face.Material);
            }
            parts.Add(new(vertices, faces));

            if (node->Child1 != null)
                Visit(node->Child1, parts);
            node = node->Child2;
        }
    }
}
