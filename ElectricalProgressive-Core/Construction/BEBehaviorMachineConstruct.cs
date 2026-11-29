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
/// </summary>
public class BEBehaviorMachineConstruct : BlockEntityBehavior
{
    private MachineConstructState? _state;
    private MachineConstructMeshBuilder? _meshBuilder;
    private MachineConstructMaterialTracker? _tracker;

    /// <summary>Incomplete: BE не должен дорисовывать свой default shape.</summary>
    public bool IsRenderingBlueprint => State.IsRenderingBlueprint;

    public bool IsFormed => State.IsFormed;

    public bool IsIncomplete => State.IsIncomplete;

    public bool IsConstructionComplete => State.IsConstructionComplete;

    public bool IsReady => State.IsReady;

    public bool HasConstruction => State.HasConstruction;

    private MachineConstructState State
    {
        get
        {
            if (_state == null)
            {
                _state = MachineConstructState.CreateFromBlockAttributes(Blockentity, Api);
            }
            return _state!;
        }
    }

    private MachineConstructMeshBuilder MeshBuilder
    {
        get
        {
            if (_meshBuilder == null)
            {
                _meshBuilder = MachineConstructMeshBuilder.Create(Blockentity, Api);
            }
            return _meshBuilder!;
        }
    }

    private MachineConstructMaterialTracker Tracker
    {
        get
        {
            if (_tracker == null)
            {
                _tracker = MachineConstructMaterialTracker.Create(Blockentity, Api);
                _tracker.BrokenDropsRatio = 1f; // default — InitFromBlockAttributes sets it later
            }
            return _tracker!;
        }
    }

    public BEBehaviorMachineConstruct(BlockEntity blockentity) : base(blockentity)
    {
    }

    public override void Initialize(ICoreAPI api, JsonObject properties)
    {
        base.Initialize(api, properties);
        State.InitFromBlockAttributes();
    }

    public bool TryConstruct(IPlayer byPlayer)
    {
        if (Api == null || State.Rcc == null || State.IsFormed)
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
        if (State.Forming || Api == null || Api.Side != EnumAppSide.Server || State.IsFormed)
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
        => State.GetInteractionHelp(world, forPlayer);

    public ItemStack[] GetMaterialDrops()
        => Tracker.GetMaterialDrops(State);

    public ItemStack? GetIncompleteControllerStack()
        => State.GetIncompleteControllerStack();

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
        if (State.IsFormed || State.Rcc == null)
            return false;

        return MeshBuilder.OnTesselation(mesher, tessThreadTesselator, State,
            Tracker.FillR, Tracker.FillG, Tracker.FillB, Tracker.FillA);
    }

    public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor worldAccessForResolve)
    {
        base.FromTreeAttributes(tree, worldAccessForResolve);

        var stageBefore = State.VisualStageKey(MeshBuilder.RevealedStages);

        if (State.Rcc != null)
            State.Rcc.FromTreeAttributes(tree);
        else
            State.PendingTree = tree.Clone() as ITreeAttribute ?? tree;

        if (tree.HasAttribute("constructRevealedStages"))
            MeshBuilder.RevealedStages = Math.Max(MeshBuilder.RevealedStages, tree.GetInt("constructRevealedStages"));

        // Sync revealed from Rcc after deserialization
        if (State.Rcc != null)
        {
            var max = State.Rcc.CurrentCompletedStage;
            if (max > MeshBuilder.RevealedStages)
                MeshBuilder.RevealedStages = max;
            var mats = State.CountMaterialStagesCompleted();
            if (mats > MeshBuilder.RevealedStages)
                MeshBuilder.RevealedStages = mats;
        }

        Tracker.ConsumedMaterials.Clear();
        if (tree["consumedMats"] is TreeAttribute matsTree)
        {
            foreach (var kv in matsTree)
            {
                if (kv.Value is ItemstackAttribute { value: not null } isa)
                    Tracker.ConsumedMaterials.Add(isa.value.Clone());
            }
        }

        if (State.VisualStageKey(MeshBuilder.RevealedStages) != stageBefore || !MeshBuilder.MeshReady)
            InvalidateMesh();
    }

    public override void ToTreeAttributes(ITreeAttribute tree)
    {
        base.ToTreeAttributes(tree);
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
