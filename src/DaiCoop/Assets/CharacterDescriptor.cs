using System;
using System.Collections.Generic;

namespace DaiCoop.Assets;

internal sealed class CharacterDescriptor
{
    public string Id { get; }
    public string[] ResourcePaths { get; }
    public string[] SpawnItemNames { get; }
    public string[] ObjectNames { get; }
    public string[] RequiredChildNames { get; }
    public IReadOnlyDictionary<string, string> PartMaterialNames { get; }
    public string[] RejectedMaterialSubstrings { get; }

    public CharacterDescriptor(
        string id,
        string[] resourcePaths,
        string[] spawnItemNames,
        string[] objectNames,
        string[] requiredChildNames,
        IReadOnlyDictionary<string, string> partMaterialNames = null,
        string[] rejectedMaterialSubstrings = null)
    {
        Id = id;
        ResourcePaths = resourcePaths ?? Array.Empty<string>();
        SpawnItemNames = spawnItemNames ?? Array.Empty<string>();
        ObjectNames = objectNames ?? Array.Empty<string>();
        RequiredChildNames = requiredChildNames ?? Array.Empty<string>();
        PartMaterialNames = partMaterialNames ?? new Dictionary<string, string>();
        RejectedMaterialSubstrings = rejectedMaterialSubstrings ?? Array.Empty<string>();
    }
}
