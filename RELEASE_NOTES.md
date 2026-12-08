# AnimeStudio v1.9.10

- Prunes unused serialized TypeTree entries when writing retained runtime effect packages (`prefab-reference-closure-v3`).
- Adds decoding for masked paged Naraka Bundles (`0xF728`) and improves LZ4 boundary validation and unreadable-Bundle / empty CAB-index diagnostics.
- Resolves Unity built-in `unity default resources` and `unity_builtin_extra` references when loading Naraka prefabs.
- Windows x64 GUI and CLI packages are available for .NET 9 and .NET 10.

# AnimeStudio v1.9.9

- Exports Endfield facial morph mapping data from supported MonoBehaviour assets for EFF animation authoring.
- Adds an experimental ACL AnimationClip fixture writer for validation. Regular author exports retain their existing path.
- Windows x64 GUI and CLI packages are available for .NET 9 and .NET 10.

# AnimeStudio v1.9.8

- Export selected Endfield meshes with their source prefabs from the EFF menu. Select a source prefab when a mesh has multiple matching consumers.
- Uses the Endfield asset index to locate matching prefab candidates and preserves source information for later refreshes.
- Groups EFF export and maintenance commands by purpose.

# AnimeStudio v1.9.7

- Reduces memory use while opening layered Endfield VFS files, validates metadata counts before allocation, and improves fallback to base-game payloads.
- Reuses unchanged Bundle index ranges and resumes only verified checkpoints, avoiding repeated full-index work after interrupted builds or moved CHK files.
- Coordinates AnimeStudio, Mod Manager, and portable-index operations on one workspace lock. Contending or canceled clients release the mutex while waiting and keep compatibility with existing lock-file clients.
- Verified against the local game installation with 272,479 Bundles, 4,501,260 assets, and no failed Bundles.
- Windows x64 GUI and CLI packages are available for .NET 9 and .NET 10.

# AnimeStudio v1.9.6

- Build native AnimationClips from EFF author declarations, including transform, shape key, and material property tracks.
- Build effect Prefabs with selected emitters and resolve explicitly referenced game resources by logical path. Runtime effect packages retain the resources reachable from the exported effect.
- Windows x64 GUI and CLI packages are available for .NET 9 and .NET 10.

## AnimeStudio v1.9.5

Adds an author-owned particle Prefab workflow for building effects from scratch. It uses game-version TypeTrees as schemas while creating a separate native object graph, and preserves the source effect editing and round-trip path.

Both .NET 9 and .NET 10 Windows GUI/CLI packages remain supported.

## AnimeStudio v1.9.4

This release preserves VAT lookup UVs, vertex colors, tangent handedness, native submesh boundaries, and texture metadata in effect preview exports while retaining the v1 preview JSON compatibility aliases. Both .NET 9 and .NET 10 Windows packages remain supported.

## AnimeStudio v1.9.3

- 修复 EFFSOURCE PNG 行方向回归，恢复与 v1.9.0 相同的 V 翻转，使贴图能正确对应 Blender 模型 UV。
- 游戏 DDS 导出仍按 Blender 当前像素上下翻转一次，以匹配游戏采样方向。
- 保持 .NET 9 与 .NET 10 Windows GUI/CLI 包。

## AnimeStudio v1.9.2

- 构建脚本支持独立 `OutputRoot`，本地发布和部署不再共用或清理同一个 dist 目录。
- 输出清理仍限制在指定目录内部，避免误删其他构建结果。
- 保持 .NET 9 与 .NET 10 Windows GUI/CLI 包，发布资产在本地构建并核验。

## AnimeStudio v1.9.1

- 此版本错误地移除了来源包 PNG 的 V 翻转，导致与旧版及 Blender UV 朝向不一致；v1.9.3 已恢复。
- 索引准备窗口说明手动下载并导入 `.effindex.gz` 的步骤。
- 保持 .NET 9 与 .NET 10 Windows GUI/CLI 包。

## AnimeStudio v1.9.0

- 新增旧 Mod 迁移所需的来源资源导出，供 Mod Manager 与共享工具离线转换使用。
- 完整索引和原生作者工具使用公共资源位置；支持公共索引目录下载与校验。
- 保留来源包增量更新、共享索引重用和事务回滚。
- 同时提供 .NET 9 与 .NET 10 Windows GUI/CLI 包。
