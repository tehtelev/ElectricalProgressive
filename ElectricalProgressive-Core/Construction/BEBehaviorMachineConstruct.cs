using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace ElectricalProgressive.Construction;

/// <summary>
/// Сборка машины ПКМ: incomplete → blueprint полной модели, затем stage-shape, formed.
/// Thin facade over MachineConstructState / MeshBuilder / MaterialTracker.
/// Обработчик PCML (ПКМ) для multiblock-блоков с construction.levels.
/// </summary>
public class BEBehaviorMachineConstruct : BlockEntityBehavior
{
    private MachineConstructState? _state; // Состояние сборки (lazy init в Initialize)
    private MachineConstructMeshBuilder? _meshBuilder; // Построитель mesh (lazy init в Initialize)
    private MachineConstructMaterialTracker? _tracker; // Трекер материалов для дропов (lazy init в Initialize)

    /// <summary>Дерево, пришедшее в FromTreeAttributes до Initialize(). Хранится здесь, т.к. State создаётся заново в Initialize().</summary>
    private ITreeAttribute? _pendingTree;

    /// <summary>Incomplete: BE не должен дорисовывать свой default shape.</summary>
    public bool IsRenderingBlueprint => _state?.IsRenderingBlueprint ?? false;

    public bool IsFormed => _state?.IsFormed ?? false;

    public bool IsIncomplete => _state?.IsIncomplete ?? false;

    public bool IsConstructionComplete => _state?.IsConstructionComplete ?? false;

    public bool IsReady => _state?.IsReady ?? false;

    public bool HasConstruction => _state?.HasConstruction ?? false;

    private MachineConstructState State
    {
        get
        {
            return _state!;
        }
    }

    private MachineConstructMeshBuilder MeshBuilder
    {
        get
        {
            if (_meshBuilder == null)
                throw new InvalidOperationException("MeshBuilder not initialized — call Initialize() first");
            return _meshBuilder!;
        }
    }

    private MachineConstructMaterialTracker Tracker
    {
        get
        {
            if (_tracker == null)
                throw new InvalidOperationException("Tracker not initialized — call Initialize() first");
            return _tracker!;
        }
    }

    public BEBehaviorMachineConstruct(BlockEntity blockentity) : base(blockentity)
    {
    }

    public override void Initialize(ICoreAPI api, JsonObject properties)
    {
        base.Initialize(api, properties);

        _state = MachineConstructState.CreateFromBlockAttributes(Blockentity, Api);
        _meshBuilder = MachineConstructMeshBuilder.Create(Blockentity, Api);
        _tracker = MachineConstructMaterialTracker.Create(Blockentity, Api);
        _tracker.BrokenDropsRatio = 1f;

        var pending = _pendingTree;
        _pendingTree = null;

        // Rcc.FromTreeAttributes выполнится внутри InitFromBlockAttributes (через PendingTree)
        _state.PendingTree = pending;
        try
        {
            State.InitFromBlockAttributes();
        }
        catch (Exception)
        {
            // Если атрибуты construction.levels невалидны — не ломаем основной BE.
        }

        // Остальные данные (constructRevealedStages, consumedMats) пишутся напрямую в дерево
        if (pending != null && State.Rcc != null)
            ApplyExtraTreeData(pending);
    }

    /// <summary>Применяет данные, которые лежат в дереве вне Rcc: revealed stages и consumedMats.</summary>
    private void ApplyExtraTreeData(ITreeAttribute t)
    {
        // Применяет constructRevealedStages (max текущего) и загружает ConsumedMaterials из дерева.
        if (t.HasAttribute("constructRevealedStages"))
            MeshBuilder.RevealedStages = Math.Max(MeshBuilder.RevealedStages, t.GetInt("constructRevealedStages"));

        var max = State.Rcc!.CurrentCompletedStage;
        if (max > MeshBuilder.RevealedStages)
            MeshBuilder.RevealedStages = max;

        var mats = State.CountMaterialStagesCompleted();
        if (mats > MeshBuilder.RevealedStages)
            MeshBuilder.RevealedStages = mats;

        Tracker.ConsumedMaterials.Clear();
        if (t["consumedMats"] is TreeAttribute matsTree)
        {
            foreach (var kv in matsTree)
            {
                if (kv.Value is ItemstackAttribute { value: not null } isa)
                    Tracker.ConsumedMaterials.Add(isa.value.Clone());
            }
        }
    }

    public bool TryConstruct(IPlayer byPlayer)
    {
        // ПКМ на incomplete-машину: списывает ресурсы текущего этапа, увеличивает RevealedStages,
        // инвалидит mesh и вызывает TryFormMachine если все этапы завершены.
        // Возвращает true если этап принят (ресурсы списаны) или «ещё incomplete».
        if (Api == null || _state == null || State.Rcc == null || State.IsFormed)
            return false;

        if (State.IsConstructionComplete && State.ShouldFormMachineNow())
        {
            if (Api.Side == EnumAppSide.Server)
                TryFormMachine();
            return true;
        }

        if (!State.Rcc.OnInteract(byPlayer.Entity, byPlayer.Entity.RightHandItemSlot))
            return false;

        if (Api.Side == EnumAppSide.Server)
            Tracker.RecordMaterialsForCompletedStage(State.Rcc.CurrentCompletedStage, State);

        MeshBuilder.RevealedStages = Math.Max(MeshBuilder.RevealedStages, State.Rcc.CurrentCompletedStage);
        MeshBuilder.RevealedStages = Math.Max(MeshBuilder.RevealedStages, State.CountMaterialStagesCompleted());

        InvalidateMesh();
        Blockentity.MarkDirty(true);

        if (Api is ICoreClientAPI capi)
            capi.World.BlockAccessor.MarkBlockDirty(Blockentity.Pos);

        if (State.ShouldFormMachineNow() && Api.Side == EnumAppSide.Server)
            TryFormMachine();

        return true;
    }

    private void TryFormMachine()
    {
        // Завершение сборки: заменяет блок на formed-вариант, запускает звуковой эффект (anvil),
        // обновляет соседей (TriggerNeighbourBlockUpdate) и передаёт ConsumedMaterials новому BE (если multiblock).
        // Вызывается только на сервере.
        if (_state == null || State.Forming || Api == null || Api.Side != EnumAppSide.Server || State.IsFormed)
            return;
        if (!State.ShouldFormMachineNow())
            return;

        if (Blockentity.Block?.Variant == null ||
            !Blockentity.Block.Variant.ContainsKey(State.StateVariant))
        {
            Blockentity.MarkDirty(true);
            return;
        }

        State.Forming = true;
        try
        {
            if (Tracker.ConsumedMaterials.Count == 0)
                Tracker.RebuildConsumedMaterialsFromStages(State);

            var formedBlock = Api.World.GetBlock(
                Blockentity.Block.CodeWithVariant(State.StateVariant, State.FormedState));
            if (formedBlock == null)
            {
                Api.World.Logger.Error("MachineConstruct: formed block not found for {0}",
                    Blockentity.Block.Code);
                return;
            }

            var pos = Blockentity.Pos;
            Blockentity.MarkDirty(true);
            Api.World.BlockAccessor.ExchangeBlock(formedBlock.Id, pos);

            var placed = Api.World.BlockAccessor.GetBlock(pos);
            var mb = placed.GetBehavior<BlockBehaviorMultiblock>();
            if (mb != null)
            {
                var handling = EnumHandling.PassThrough;
                mb.OnBlockPlaced(Api.World, pos, ref handling);
            }

            var be = Api.World.BlockAccessor.GetBlockEntity(pos);
            if (be != null)
            {
                be.Block = placed;
                var construct = be.GetBehavior<BEBehaviorMachineConstruct>();
                if (construct != null && !ReferenceEquals(construct, this) && Tracker.ConsumedMaterials.Count > 0)
                    construct.ReplaceConsumedMaterials(Tracker.ConsumedMaterials);
            }

            be?.MarkDirty(true);
            Api.World.BlockAccessor.MarkBlockDirty(pos);
            // Соседи (в т.ч. термогенератор) — пересчитать после form
            Api.World.BlockAccessor.TriggerNeighbourBlockUpdate(pos);
            Api.World.PlaySoundAt(
                new AssetLocation("game:sounds/block/anvil"),
                pos.X + 0.5, pos.Y + 0.5, pos.Z + 0.5, null);
        }
        finally
        {
            State.Forming = false;
        }
    }

    internal void ReplaceConsumedMaterials(IEnumerable<ItemStack> materials)
        => Tracker.ReplaceConsumedMaterials(materials);

    public WorldInteraction[]? GetInteractionHelp(IWorldAccessor world, IPlayer forPlayer)
        => _state?.GetInteractionHelp(world, forPlayer);

    public ItemStack[] GetMaterialDrops()
    {
        if (_state == null || _tracker == null)
            return Array.Empty<ItemStack>();
        return _tracker.GetMaterialDrops(_state);
    }

    // ——— Mesh / shapes ———

    private void InvalidateMesh()
    {
        if (_meshBuilder != null)
            _meshBuilder.InvalidateMesh();
    }

    // Invalidate the cached mesh (and the static blueprint texture position) when the
    // chunk unloads or the block is removed. The cached mesh carries a texture atlas id
    // and the static _flatTexPos a GL atlas texture id that become stale after a world
    // reload / reconnect (same client process). With a stale id, JsonTesselator throws
    // RetryTesselationException ("textureid did not yet match an atlas pool") and, because
    // EnsureMesh() reuses the stale cached mesh on every re-tesselation, the chunk never
    // renders. Clearing them forces a rebuild against the fresh atlas pool.
    public override void OnBlockUnloaded()
    {
        base.OnBlockUnloaded();
        InvalidateMesh();
        if (_meshBuilder != null)
            _meshBuilder.OnBlockUnloaded();
    }

    public override void OnBlockRemoved()
    {
        base.OnBlockRemoved();
        InvalidateMesh();
        if (_meshBuilder != null)
            _meshBuilder.OnBlockRemoved();
    }

    public override bool OnTesselation(ITerrainMeshPool mesher, ITesselatorAPI tessThreadTesselator)
    {
        if (_state == null || _meshBuilder == null || _tracker == null)
            return false;
        if (State.IsFormed || State.Rcc == null)
            return false;

        return MeshBuilder.OnTesselation(mesher, tessThreadTesselator, State,
            Tracker.FillR, Tracker.FillG, Tracker.FillB, Tracker.FillA);
    }

    public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor worldAccessForResolve)
    {
        // При загрузке мира FromTreeAttributes вызывается ДО Initialize() (Api == null).
        // Если State/Rcc ещё нет — запоминаем дерево в _pendingTree, Initialize() применит его.
        // Если Rcc уже есть — применяем напрямую и инвалидируем mesh если этап изменился.
        base.FromTreeAttributes(tree, worldAccessForResolve);

        // Зависимости здесь не создаём — Initialize() создаёт их заново и затёр бы всё.
        if (Api == null || _state == null || _meshBuilder == null || _tracker == null || _state.Rcc == null)
        {
            _pendingTree = tree.Clone();
            return;
        }

        // Rcc уже есть → применяем напрямую
        var stageBefore = 0;
        try { stageBefore = State.VisualStageKey(MeshBuilder.RevealedStages); } catch { /* safe fallback */ }

        State.Rcc.FromTreeAttributes(tree);
        ApplyExtraTreeData(tree);

        if (State.VisualStageKey(MeshBuilder.RevealedStages) != stageBefore || !MeshBuilder.MeshReady)
            InvalidateMesh();
    }

    public override void ToTreeAttributes(ITreeAttribute tree)
    {
        // Сохраняет Rcc, constructRevealedStages и ConsumedMaterials в дерево.
        // Если Initialize ещё не прошёл — копирует _pendingTree (загружено до инициализации).
        base.ToTreeAttributes(tree);

        if (_state == null || _meshBuilder == null || _tracker == null)
        {
            // Initialize ещё не прошёл — не затираем данные, сохраняем то, что прочитали.
            if (_pendingTree != null)
            {
                foreach (var kv in _pendingTree)
                    tree[kv.Key] = kv.Value;
            }
            return;
        }

        State.Rcc?.ToTreeAttributes(tree);
        tree.SetInt("constructRevealedStages", MeshBuilder.RevealedStages);

        if (Tracker.ConsumedMaterials.Count > 0)
        {
            var mats = new TreeAttribute();
            for (var i = 0; i < Tracker.ConsumedMaterials.Count; i++)
                mats["m" + i] = new ItemstackAttribute(Tracker.ConsumedMaterials[i].Clone());
            tree["consumedMats"] = mats;
        }
    }

    public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc)
    {
        // Выводит текст «Не завершено» + подсказку + прогресс (этап X/Y).
        // Только если HasConstruction && !IsReady.
        base.GetBlockInfo(forPlayer, dsc);

        if (!HasConstruction || IsReady)
            return;

        dsc.AppendLine(Lang.Get("electricalprogressivecore:construction-incomplete"));
        dsc.AppendLine(Lang.Get("electricalprogressivecore:construction-hint"));
        if (State.Rcc?.Stages is { Length: > 0 })
        {
            var stage = State.RenderStageIndex(MeshBuilder.RevealedStages);
            dsc.AppendLine(Lang.Get("electricalprogressivecore:construction-progress", stage + 1, State.Rcc.Stages.Length));
        }
    }
}