using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace ElectricalProgressive.Construction;

/// <summary>
/// Построение mesh: shape resolution, selective elements, tesselation, blueprint texture.
/// Вынесен из BEBehaviorMachineConstruct (~300 строк).
/// </summary>
public class MachineConstructMeshBuilder
{
    private readonly ICoreAPI _api; // API текущего блока (server/client)
    private readonly BlockEntity _be; // Блок-сущность, для которой строится mesh

    public MeshData? Mesh { get; set; } // Текущий построенный меш
    public bool MeshReady { get; set; } // Меш валиден и готов к рендеру
    public int MeshStage { get; set; } = int.MinValue; // Ключ визуального этапа, для которого собран Mesh (инвалидация)
    public int RevealedStages { get; set; } // Количество раскрытых этапов сборки (от 0 до levels.Length)

    /// <summary>Создаёт builder из блока.</summary>
    public static MachineConstructMeshBuilder Create(BlockEntity be, ICoreAPI api) => new(be, api);

    private MachineConstructMeshBuilder(BlockEntity be, ICoreAPI api)
    {
        _be = be;
        _api = api;
    }

    public void InvalidateMesh()
    {
        Mesh = null;
        MeshReady = false;
        MeshStage = int.MinValue;
    }

    // Invalidate the cached mesh (and the static blueprint texture position) when the
    // chunk unloads or the block is removed. The cached mesh carries a texture atlas id
    // and the static _flatTexPos a GL atlas texture id that become stale after a world
    // reload / reconnect (same client process). With a stale id, JsonTesselator throws
    // RetryTesselationException ("textureid did not yet match an atlas pool") and, because
    // EnsureMesh() reuses the stale cached mesh on every re-tesselation, the chunk never
    // renders. Clearing them forces a rebuild against the fresh atlas pool.
    public void OnBlockUnloaded()
    {
        InvalidateMesh();
        MachineConstructMeshUtils.FlatTexPos = null;
    }

    public void OnBlockRemoved()
    {
        InvalidateMesh();
        MachineConstructMeshUtils.FlatTexPos = null;
    }

    private string? GetStageShapePath(MachineConstructState state)
    {
        // Возвращает path shape-а для текущего этапа (levels[revealedStages]).
        // Если levels нет — возвращает full blueprint. Ищет ближайший непустой Shape сначала "назад", потом "вперёд".
        if (state.Levels is not { Length: > 0 })
            return GetFullShapePath(state);

        var idx = Math.Clamp(RenderStageIndex(RevealedStages, state.Levels!.Length, state.Rcc?.CurrentCompletedStage ?? -1), 0, state.Levels.Length - 1);

        // Ищем ближайший непустой Shape сначала "назад", потом "вперёд"
        for (var i = idx; i >= 0; i--)
        {
            var shape = state.Levels[i]?.Shape;
            if (!string.IsNullOrEmpty(shape))
                return shape;
        }

        for (var i = idx + 1; i < state.Levels.Length; i++)
        {
            var shape = state.Levels[i]?.Shape;
            if (!string.IsNullOrEmpty(shape))
                return shape;
        }

        return GetFullShapePath(state);
    }

    private int RenderStageIndex(int revealedStages, int levelsLength, int currentCompletedStage)
    {
        // Индекс этапа для рендера: max(revealedStages, currentCompletedStage), clamped к уровням.
        // Если levels нет — возвращает просто max.
        if (levelsLength <= 0)
            return Math.Max(revealedStages, currentCompletedStage);

        var idx = Math.Max(currentCompletedStage, revealedStages);
        return GameMath.Clamp(idx, 0, levelsLength - 1);
    }

    private string? GetFullShapePath(MachineConstructState state)
    {
        // Возвращает path полного blueprint: сначала из BlueprintShape, потом из последнего уровня с shape,
        // потом из formed-блока (shape/base).
        if (!string.IsNullOrEmpty(state.BlueprintShape))
            return state.BlueprintShape;

        if (state.Levels is { Length: > 0 })
        {
            for (var i = state.Levels.Length - 1; i >= 0; i--)
            {
                if (!string.IsNullOrEmpty(state.Levels[i]?.Shape))
                    return state.Levels[i]!.Shape;
            }
        }

        return GetFormedBlockShapePath(state);
    }

    private string? GetFormedBlockShapePath(MachineConstructState state)
    {
        // Извлекает path shape из formed-блока (убирает "shapes/" и ".json").
        // Учитывает domain: если domain ≠ game и отличается от блока, возвращает "domain:path".
        var formed = ResolveFormedBlock(state);
        var baseLoc = formed?.Shape?.Base;
        if (baseLoc?.Path == null)
            return null;

        var path = baseLoc.Path.Replace('\\', '/');
        if (path.StartsWith("shapes/", StringComparison.OrdinalIgnoreCase))
            path = path["shapes/".Length..];
        if (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            path = path[..^5];

        if (!string.IsNullOrEmpty(baseLoc.Domain) && baseLoc.Domain != "game"
            && formed?.Code != null && baseLoc.Domain != formed.Code.Domain)
            return baseLoc.Domain + ":" + path;

        return path;
    }

    private Block? ResolveFormedBlock(MachineConstructState state)
    {
        var block = _be.Block;
        if (block?.Variant != null && block.Variant.ContainsKey(state.StateVariant))
        {
            var formed = _api?.World.GetBlock(block.CodeWithVariant(state.StateVariant, state.FormedState));
            if (formed != null)
                return formed;
        }

        return block;
    }

    private Shape? LoadShape(string shapePath)
    {
        if (string.IsNullOrEmpty(shapePath) || _api == null)
            return null;

        var domain = _be.Block?.Code?.Domain ?? "game";
        var loc = AssetLocation.Create(shapePath, domain)
            .WithPathPrefixOnce("shapes/")
            .WithPathAppendixOnce(".json");
        var shape = Shape.TryGet(_api, loc);
        if (shape != null)
            return shape;

        if (shapePath.Contains(':'))
        {
            shape = Shape.TryGet(_api, AssetLocation.Create(shapePath)
                .WithPathPrefixOnce("shapes/")
                .WithPathAppendixOnce(".json"));
            if (shape != null)
                return shape;
        }

        return null;
    }

    private Shape? LoadFullShape(MachineConstructState state)
    {
        var path = GetFullShapePath(state);
        if (!string.IsNullOrEmpty(path))
        {
            var s = LoadShape(path!);
            if (s != null)
                return s;
        }

        var formed = ResolveFormedBlock(state);
        if (formed?.Shape?.Base != null)
        {
            var s = Shape.TryGet(_api, formed.Shape.Base.Clone()
                .WithPathPrefixOnce("shapes/")
                .WithPathAppendixOnce(".json"));
            if (s != null)
                return s;
        }

        if (formed?.ShapeInventory?.Base != null)
        {
            var s = Shape.TryGet(_api, formed.ShapeInventory.Base.Clone()
                .WithPathPrefixOnce("shapes/")
                .WithPathAppendixOnce(".json"));
            if (s != null)
                return s;
        }

        return null;
    }

    public string[]? GetSelectiveElementsForStage(MachineConstructState state)
    {
        if (state.Levels is not { Length: > 0 })
            return null;

        var idx = Math.Clamp(RevealedStages, 0, state.Levels.Length - 1);
        var set = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i <= idx; i++)
        {
            var level = state.Levels[i];
            if (level?.AddElements is { Length: > 0 })
            {
                foreach (var add in level.AddElements)
                    set.Add(add);
            }
            if (level?.RemoveElements is { Length: > 0 })
            {
                foreach (var rem in level.RemoveElements)
                    set.Remove(rem);
            }
        }

        return set.Count > 0 ? set.ToArray() : null;
    }

    private void ApplyBlockShapeOffset(MeshData mesh)
    {
        var sh = _be.Block?.Shape;
        if (sh == null)
            return;
        if (sh.offsetX == 0 && sh.offsetY == 0 && sh.offsetZ == 0)
            return;
        mesh.Translate(sh.offsetX, sh.offsetY, sh.offsetZ);
    }

    private static TextureAtlasPosition GetFlatTexture(ICoreClientAPI capi)
    {
        if (MachineConstructMeshUtils.FlatTexPos != null)
            return MachineConstructMeshUtils.FlatTexPos;

        try
        {
            if (capi.BlockTextureAtlas.GetOrInsertTexture(MachineConstructMeshUtils.FlatTexLoc, out _, out var pos, null, 0.005f)
                && pos != null)
            {
                MachineConstructMeshUtils.FlatTexPos = pos;
                return pos;
            }
        }
        catch (Exception ex)
        {
            capi.Logger.Error("[MachineConstruct] blueprint texture: {0}", ex);
        }

        return capi.BlockTextureAtlas.UnknownTexturePosition;
    }

    private static bool HasDrawables(MeshData? mesh)
        => mesh is { VerticesCount: > 0, IndicesCount: > 0 };

    private static void SetRenderPass(MeshData mesh, EnumChunkRenderPass pass)
    {
        var ipf = mesh.IndicesPerFace > 0 ? mesh.IndicesPerFace : 3;
        var faces = Math.Max(1, mesh.IndicesCount / ipf);
        if (faces * ipf != mesh.IndicesCount && mesh.IndicesCount > 0)
            faces = Math.Max(1, mesh.IndicesCount / 3);

        if (mesh.RenderPassesAndExtraBits == null || mesh.RenderPassesAndExtraBits.Length != faces)
            mesh.RenderPassesAndExtraBits = new short[faces];
        mesh.RenderPassesAndExtraBits.Fill((short)pass);
    }

    public MeshData? BuildMesh(ITesselatorAPI tesselator, ICoreClientAPI capi, MachineConstructState state, byte fillR, byte fillG, byte fillB, byte fillA)
    {
        // Строит mesh: если этап 0 и нет материалов — blueprint (TintBlueprint); иначе stage-shape с selective elements.
        // Возвращает null если shape не найден или меш пустой.
        var rot = new Vec3f(0, MachineConstructMeshUtils.GetBlockRotationY(_be.Block), 0);

        var showBlueprint = (state.Rcc?.CurrentCompletedStage ?? 0) <= 0
            && state.CountMaterialStagesCompleted() <= 0
            && RevealedStages <= 0;

        if (showBlueprint)
        {
            var full = LoadFullShape(state);
            if (full == null)
                return null;

            var flat = GetFlatTexture(capi);
            tesselator.TesselateShape(
                "MachineConstructBP", full, out var solid, new MachineConstructMeshUtils.FlatTexSource(capi, flat), rot,
                0, 0, 0, null, null);
            if (!HasDrawables(solid))
                return null;

            var mesh = MachineConstructMeshUtils.TintBlueprint(solid, flat, fillR, fillG, fillB, fillA);
            ApplyBlockShapeOffset(mesh);
            mesh.Translate(0f, 0.01f, 0f);
            return mesh;
        }

        var shape = LoadFullShape(state);
        if (shape == null)
            return null;

        var selective = GetSelectiveElementsForStage(state);
        try
        {
            var texSrc = new ShapeTextureSource(capi, shape, "MachineConstructStage");
            tesselator.TesselateShape("MachineConstructStage", shape, out var mesh, texSrc, rot,
                0, 0, 0, null, selective);

            if (!HasDrawables(mesh))
            {
                var texBlock = ResolveFormedBlock(state) ?? _be.Block;
                if (texBlock != null)
                    tesselator.TesselateShape(texBlock, shape, out mesh, rot, null, null);
            }

            if (!HasDrawables(mesh))
                return null;

            SetRenderPass(mesh!, EnumChunkRenderPass.Opaque);
            ApplyBlockShapeOffset(mesh!);
            mesh!.Translate(0f, 0.01f, 0f);
            return mesh;
        }
        catch (Exception ex)
        {
            _api?.World.Logger.Warning("[MachineConstruct] stage mesh: {0}", ex.Message);
            return null;
        }
    }

    /// <summary>Кэширует mesh по VisualStageKey: если ключ совпадает — возвращает кэш. Иначе инвалидирует и перестраивает.</summary>
    public void EnsureMesh(ITesselatorAPI tesselator, ICoreClientAPI capi, MachineConstructState state, byte fillR, byte fillG, byte fillB, byte fillA)
    {
        if (_api is not ICoreClientAPI || state.IsFormed || state.Rcc == null)
            return;

        var key = state.VisualStageKey(RevealedStages);
        if (MeshReady && MeshStage == key && HasDrawables(Mesh))
            return;

        InvalidateMesh();

        try
        {
            Mesh = BuildMesh(tesselator, capi, state, fillR, fillG, fillB, fillA);
            MeshStage = key;
            MeshReady = HasDrawables(Mesh);
        }
        catch (Exception ex)
        {
            _api.World.Logger.Error("[MachineConstruct] mesh build failed: {0}", ex);
            InvalidateMesh();
        }
    }

    /// <summary>Метод тесселяции: вызывает EnsureMesh и добавляет результат в mesher. Возвращает false если IsFormed или Rcc == null.</summary>
    public bool OnTesselation(ITerrainMeshPool mesher, ITesselatorAPI tessThreadTesselator, MachineConstructState state, byte fillR, byte fillG, byte fillB, byte fillA)
    {
        if (state.IsFormed || state.Rcc == null)
            return false;

        EnsureMesh(tessThreadTesselator, (ICoreClientAPI)_api, state, fillR, fillG, fillB, fillA);
        if (!HasDrawables(Mesh))
            return false;

        mesher.AddMeshData(Mesh);
        return true;
    }
}
