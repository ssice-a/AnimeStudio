using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using AnimeStudio;
using AssetObject = AnimeStudio.Object;

namespace AnimeStudio.GUI;

// Read only the selected Prefab graph, not every decoded object/texture in its
// multi-costume bundles. Bundle streams stay lazy until a referenced object is used.
internal sealed class NarakaPrefabLoader : IDisposable
{
    internal sealed record PrefabReference(GameObject Owner, string Path);

    internal readonly AssetsManager Manager;
    private readonly string sourcePath;
    private readonly Dictionary<string, SerializedFile> files;
    private readonly Dictionary<SerializedFile, Dictionary<long, ObjectInfo>> objects;
    private readonly HashSet<string> reading = new(StringComparer.Ordinal);
    private readonly HashSet<string> missingExternalFiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(string Path, Exception Error)> dependencyErrors = new();
    private Dictionary<string, string> logicalPaths;
    private readonly Dictionary<AssetObject, Mesh> runtimeMeshes = new();
    internal readonly Dictionary<Mesh, AssetObject> RuntimeMeshSources = new();
    internal NarakaPrefabLoader(string source)
    {
        sourcePath = Path.GetFullPath(source);
        Manager = new AssetsManager { Game = GameManager.GetGameByType(GameType.Naraka),
            SkipProcess = true, ResolveDependencies = true };
        Exception sourceError = null;
        void RecordSourceError(string path, Exception error)
        {
            if (string.Equals(path, sourcePath, StringComparison.OrdinalIgnoreCase))
                sourceError = error;
            else
                dependencyErrors.Add((path ?? string.Empty, error));
        }

        Manager.BundleLoadFailed += RecordSourceError;
        try
        {
            Manager.LoadFiles(new[] { sourcePath }, mergeSplitAssets: false);
            if (sourceError != null)
                throw new InvalidDataException($"Unable to read Naraka Bundle '{Path.GetFileName(sourcePath)}': {sourceError.Message}", sourceError);
            files = Manager.assetsFileList.ToDictionary(f => f.fileName, StringComparer.OrdinalIgnoreCase);
            objects = files.Values.ToDictionary(f => f, f => f.m_Objects.ToDictionary(o => o.m_PathID));
        }
        catch { Manager.Clear(); throw; }
        finally { Manager.BundleLoadFailed -= RecordSourceError; }
    }

    internal GameObject FindRoot(string container, string source)
    {
        var roots = new List<GameObject>();
        foreach (var file in files.Values.Where(f => string.Equals(f.originalPath, source, StringComparison.OrdinalIgnoreCase)))
        foreach (var info in file.m_Objects.Where(o => o.classID == (int)ClassIDType.AssetBundle))
        {
            var bundle = (AssetBundle)Read(file, info.m_PathID);
            foreach (var entry in bundle.m_Container.Where(e => string.Equals(e.Key.Replace('\\', '/'), container, StringComparison.OrdinalIgnoreCase)))
                if (Resolve(entry.Value.asset, file) is GameObject root && !roots.Contains(root)) roots.Add(root);
        }
        if (roots.Count != 1) throw new InvalidDataException($"Expected one Prefab root for {container}, found {roots.Count}");
        Visit(roots[0], new HashSet<Transform>());
        return roots[0];
    }

    private void Visit(GameObject gameObject, HashSet<Transform> visited)
    {
        foreach (var pointer in gameObject.m_Components)
        {
            var component = Resolve(pointer, gameObject.assetsFile);
            switch (component)
            {
                case Transform transform: gameObject.m_Transform = transform; break;
                case MeshFilter filter: gameObject.m_MeshFilter = filter; break;
                case SkinnedMeshRenderer skinned: gameObject.m_SkinnedMeshRenderer = skinned; break;
                case MeshRenderer renderer: gameObject.m_MeshRenderer = renderer; break;
            }
        }
        var node = gameObject.m_Transform ?? throw new InvalidDataException("Prefab object has no Transform: " + gameObject.Name);
        if (!visited.Add(node)) throw new InvalidDataException("Cycle in Prefab Transform hierarchy");
        foreach (var pointer in node.m_Children)
        {
            var child = Require(pointer, node.assetsFile);
            Visit(Require(child.m_GameObject, child.assetsFile), visited);
        }
    }

    internal T Require<T>(PPtr<T> pointer, SerializedFile owner) where T : AssetObject =>
        Resolve(pointer, owner) ?? throw new InvalidDataException($"Unresolved {typeof(T).Name}: {owner.fileName}:{pointer?.m_FileID}:{pointer?.m_PathID}");

    internal AssetObject FieldReference(object value, AssetObject owner)
    {
        if (value is not OrderedDictionary reference || !reference.Contains("m_FileID") || !reference.Contains("m_PathID")) return null;
        return Resolve(new PPtr<AssetObject>(Convert.ToInt32(reference["m_FileID"]),
            Convert.ToInt64(reference["m_PathID"]), owner.assetsFile), owner.assetsFile);
    }

    internal string ScriptClassName(AssetObject component)
    {
        var fields = Fields(component);
        var script = FieldReference(fields?["m_Script"], component);
        return script == null ? null : Fields(script)?["m_ClassName"]?.ToString();
    }

    internal IReadOnlyList<PrefabReference> PrefabLoaderReferences(GameObject root)
    {
        var references = new List<PrefabReference>();
        foreach (var gameObject in EndfieldPrefabDocument.GetHierarchy(root))
        foreach (var pointer in gameObject.m_Components)
        {
            if (ReferenceType(pointer.Cast<AssetObject>(), gameObject.assetsFile) != ClassIDType.MonoBehaviour)
                continue;
            var component = Resolve(pointer.Cast<AssetObject>(), gameObject.assetsFile);
            if (component == null || !string.Equals(ScriptClassName(component), "PrefabLoader", StringComparison.Ordinal))
                continue;
            var fields = Fields(component);
            var path = fields?["path"]?.ToString()?.Replace('\\', '/').Trim();
            if (!string.IsNullOrWhiteSpace(path)) references.Add(new PrefabReference(gameObject, path));
        }
        return references;
    }

    internal IReadOnlyList<(AssetObject Asset, string FieldPath)> ReferencedResources(AssetObject component)
    {
        var result = new List<(AssetObject Asset, string FieldPath)>();
        var visitedSprites = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Visit(Fields(component), component, string.Empty);
        return result;

        void Visit(object value, AssetObject owner, string path)
        {
            if (value is OrderedDictionary dictionary)
            {
                if (dictionary.Contains("m_FileID") && dictionary.Contains("m_PathID"))
                {
                    var asset = FieldReference(dictionary, owner);
                    if (asset == null) return;
                    if (asset.type is ClassIDType.Mesh or ClassIDType.Material or ClassIDType.Texture2D or
                        ClassIDType.Texture2DArray or ClassIDType.Sprite)
                        result.Add((asset, path));
                    if (asset.type == ClassIDType.Sprite && visitedSprites.Add(NarakaPackageWriter.Identity(asset)))
                        Visit(Fields(asset), asset, path + ".sprite");
                    return;
                }

                foreach (DictionaryEntry entry in dictionary)
                    Visit(entry.Value, owner, path.Length == 0 ? entry.Key.ToString() : path + "." + entry.Key);
                return;
            }

            if (value is IEnumerable sequence && value is not string)
            {
                var index = 0;
                foreach (var item in sequence)
                    Visit(item, owner, path + "[" + index++ + "]");
            }
        }
    }

    internal Mesh RendererMesh(GameObject gameObject, Renderer renderer)
    {
        var native = renderer is SkinnedMeshRenderer skin ? skin.m_Mesh : gameObject.m_MeshFilter?.m_Mesh;
        if (native != null && !native.IsNull) return Require(native, renderer.assetsFile);
        var sources = new List<AssetObject>();
        foreach (var pointer in gameObject.m_Components)
        {
            var component = Resolve(pointer.Cast<AssetObject>(), gameObject.assetsFile);
            if (component?.type != ClassIDType.MonoBehaviour) continue;
            var fields = Fields(component);
            if (FieldReference(fields?["_renderer"], component) != renderer) continue;
            var source = FieldReference(fields?["avatarMeshAsset"], component);
            if (source != null && !sources.Contains(source)) sources.Add(source);
        }
        if (sources.Count != 1) throw new InvalidDataException($"Renderer {gameObject.Name} ({NarakaPackageWriter.Identity(renderer)}) has no native Mesh and {sources.Count} exact avatarMeshAsset references");
        var asset = sources[0];
        if (!runtimeMeshes.TryGetValue(asset, out var mesh))
        {
            mesh = NarakaRuntimeMesh.Decode(asset, Fields(asset) ?? throw new InvalidDataException("Runtime mesh has no TypeTree"));
            runtimeMeshes.Add(asset, mesh); RuntimeMeshSources.Add(mesh, asset);
        }
        return mesh;
    }

    internal string LogicalPath(AssetObject value)
    {
        if (logicalPaths == null)
        {
            logicalPaths = new(StringComparer.OrdinalIgnoreCase);
            foreach (var file in files.Values)
            foreach (var info in file.m_Objects.Where(o => o.classID == (int)ClassIDType.AssetBundle))
            foreach (var entry in ((AssetBundle)Read(file, info.m_PathID)).m_Container)
            {
                var pointer = entry.Value.asset;
                var cab = pointer.m_FileID == 0 ? file.fileName : file.m_Externals[pointer.m_FileID - 1].fileName;
                logicalPaths.TryAdd(cab + ":" + pointer.m_PathID, entry.Key);
            }
        }
        return logicalPaths.GetValueOrDefault(value.assetsFile.fileName + ":" + value.m_PathID, "");
    }

    internal string ReferenceIdentity(PPtr<AssetObject> pointer, SerializedFile owner)
    {
        if (pointer == null || pointer.IsNull) return null;
        if (pointer.m_FileID < 0 || pointer.m_FileID > owner.m_Externals.Count)
            throw new InvalidDataException("Invalid source object reference");
        var cab = pointer.m_FileID == 0 ? owner.fileName : owner.m_Externals[pointer.m_FileID - 1].fileName;
        return cab.ToLowerInvariant() + ":" + pointer.m_PathID;
    }

    internal ClassIDType ReferenceType(PPtr<AssetObject> pointer, SerializedFile owner)
    {
        if (pointer == null || pointer.IsNull) return ClassIDType.UnknownType;
        if (!TryGetReferenceFile(pointer.m_FileID, owner, out var file)) return ClassIDType.UnknownType;
        return objects[file].TryGetValue(pointer.m_PathID, out var info) ? (ClassIDType)info.classID : ClassIDType.UnknownType;
    }

    internal Transform ObjectTransform(GameObject gameObject)
    {
        if (gameObject.m_Transform != null) return gameObject.m_Transform;
        foreach (var pointer in gameObject.m_Components)
            if (ReferenceType(pointer.Cast<AssetObject>(), gameObject.assetsFile) == ClassIDType.Transform)
                return gameObject.m_Transform = Require(pointer.Cast<Transform>(), gameObject.assetsFile);
        throw new InvalidDataException("Source model object has no Transform: " + gameObject.Name);
    }

    internal T Resolve<T>(PPtr<T> pointer, SerializedFile owner) where T : AssetObject
    {
        if (pointer == null || pointer.IsNull) return null;
        if (!TryGetReferenceFile(pointer.m_FileID, owner, out var file))
        {
            var name = pointer.m_FileID > 0 && pointer.m_FileID <= owner.m_Externals.Count
                ? owner.m_Externals[pointer.m_FileID - 1].fileName : "invalid file ID";
            if (dependencyErrors.Count > 0)
            {
                var first = dependencyErrors[0];
                throw new InvalidDataException(
                    $"Missing external CAB for {owner.fileName}:{pointer.m_FileID}:{pointer.m_PathID} ({name}); dependency bundle '{Path.GetFileName(first.Path)}' failed to load: {first.Error.Message}",
                    first.Error);
            }
            throw new InvalidDataException($"Missing external CAB for {owner.fileName}:{pointer.m_FileID}:{pointer.m_PathID} ({name})");
        }
        return Read(file, pointer.m_PathID) as T;
    }

    private bool TryGetReferenceFile(int fileId, SerializedFile owner, out SerializedFile file)
    {
        file = owner;
        if (fileId == 0) return true;
        if (fileId < 0 || fileId > owner.m_Externals.Count) return false;
        var name = owner.m_Externals[fileId - 1].fileName;
        if (files.TryGetValue(name, out file)) return true;
        if (missingExternalFiles.Contains(name)) return false;
        if (!name.Equals("unity default resources", StringComparison.OrdinalIgnoreCase) &&
            !name.Equals("unity_builtin_extra", StringComparison.OrdinalIgnoreCase)) return false;

        // Unity ships these serialized files beside StreamingAssets, outside AppRes.info.
        var directory = new FileInfo(sourcePath).Directory;
        while (directory != null && !directory.Name.Equals("StreamingAssets", StringComparison.OrdinalIgnoreCase))
            directory = directory.Parent;
        if (directory?.Parent == null) { missingExternalFiles.Add(name); return false; }
        var path = Path.Combine(directory.Parent.FullName, "Resources", name);
        if (!File.Exists(path)) { missingExternalFiles.Add(name); return false; }

        var resolveDependencies = Manager.ResolveDependencies;
        Manager.ResolveDependencies = false;
        try { Manager.LoadFiles(new[] { path }, mergeSplitAssets: false); }
        finally { Manager.ResolveDependencies = resolveDependencies; }
        file = Manager.assetsFileList.FirstOrDefault(f => string.Equals(f.fileName, name, StringComparison.OrdinalIgnoreCase));
        if (file == null) { missingExternalFiles.Add(name); return false; }
        files.Add(file.fileName, file);
        objects.Add(file, file.m_Objects.ToDictionary(o => o.m_PathID));
        return true;
    }

    private AssetObject Read(SerializedFile file, long pathId)
    {
        if (file.ObjectsDic.TryGetValue(pathId, out var existing)) return existing;
        if (!objects[file].TryGetValue(pathId, out var info)) throw new InvalidDataException($"Missing object {file.fileName}:{pathId}");
        var key = file.fileName + ":" + pathId;
        if (!reading.Add(key)) throw new InvalidDataException("Recursive object construction: " + key);
        try
        {
            var reader = new ObjectReader(file.reader, file, info, Manager.Game);
            AssetObject value = (ClassIDType)info.classID switch
            {
                ClassIDType.AssetBundle => new AssetBundle(reader),
                ClassIDType.GameObject => new GameObject(reader),
                ClassIDType.Transform => new Transform(reader),
                ClassIDType.MeshFilter => new MeshFilter(reader),
                ClassIDType.MeshRenderer => new MeshRenderer(reader),
                ClassIDType.SkinnedMeshRenderer => new SkinnedMeshRenderer(reader),
                ClassIDType.Mesh => new Mesh(reader),
                ClassIDType.Material => new Material(reader),
                ClassIDType.Texture2D => new Texture2D(reader),
                // Only the shader identity is needed; the compiled program is not
                // interpreted as Blender code. Shader data is decoded via TypeTree.
                _ => new AssetObject(reader),
            };
            file.AddObject(value);
            return value;
        }
        catch (Exception error) { throw new InvalidDataException($"Unable to parse {(ClassIDType)info.classID} {key}", error); }
        finally { reading.Remove(key); }
    }

    internal static System.Collections.Specialized.OrderedDictionary Fields(AssetObject asset) => asset.ToType();
    public void Dispose() => Manager.Clear();
}
