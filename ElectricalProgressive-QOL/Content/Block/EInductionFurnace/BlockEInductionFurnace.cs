using ElectricalProgressive.Content.Block;
using ElectricalProgressive.Utils;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;
using MachineConstruct = global::ElectricalProgressive.Construction.BEBehaviorMachineConstruct;
using MachineConstructAccess = global::ElectricalProgressive.Construction.MachineConstructAccess;

namespace ElectricalProgressive.Content.Block.EInductionFurnace;

public class BlockEInductionFurnace : BlockEBase, IMultiBlockInteract
{
    private WorldInteraction[] _interactions = [];

    public override bool CanAttachBlockAt(IBlockAccessor blockAccessor, Vintagestory.API.Common.Block block, BlockPos pos, BlockFacing blockFace, Cuboidi attachmentArea = null!)
    {
        return true;
    }

    public override ItemStack OnPickBlock(IWorldAccessor world, BlockPos pos)
    {
        var newState = Variant["state"] == "burned" ? "burned" : "disabled";
        var blockCode = CodeWithVariants(new()
        {
            { "state", newState },
            { "side", "north" }
        });

        return new ItemStack(world.BlockAccessor.GetBlock(blockCode));
    }

    public override void OnLoaded(ICoreAPI api)
    {
        base.OnLoaded(api);
        _interactions = ObjectCacheUtil.GetOrCreate(api, "BlockEInductionFurnaceInteractions", () =>
        {
            return new WorldInteraction[]
            {
                new()
                {
                    ActionLangCode = "electricalprogressivebasics:blockhelp-open-gui",
                    MouseButton = EnumMouseButton.Right
                }
            };
        });
    }

    public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel)
    {
        if (blockSel == null || !world.Claims.TryAccess(byPlayer, blockSel.Position, EnumBlockAccessFlags.Use))
            return false;

        return HandleInteract(world, byPlayer, blockSel.Position, blockSel);
    }

    public bool MBOnBlockInteractStart(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel, Vec3i offsetInv)
    {
        if (!world.Claims.TryAccess(byPlayer, blockSel.Position, EnumBlockAccessFlags.Use))
            return false;

        var controllerPos = MachineConstructAccess.GetControllerPos(blockSel.Position, offsetInv);
        return HandleInteract(world, byPlayer, controllerPos, blockSel, offsetInv);
    }

    bool HandleInteract(IWorldAccessor world, IPlayer byPlayer, BlockPos controllerPos, BlockSelection blockSel, Vec3i? offsetInv = null)
    {
        blockSel.Block = this;

        bool built;
        if (offsetInv == null)
            built = MachineConstructAccess.TryConstructInteract(world, byPlayer, controllerPos);
        else
            built = MachineConstructAccess.TryConstructInteract(world, byPlayer, blockSel.Position, offsetInv);

        if (built)
            return true;

        var be = world.BlockAccessor.GetBlockEntity(controllerPos);
        var construct = be?.GetBehavior<MachineConstruct>();
        if (construct != null && construct.HasConstruction && !construct.IsReady)
        {
            (world.Api as ICoreClientAPI)?.TriggerIngameError(this, "incomplete",
                Lang.Get("electricalprogressivebasics:structure-incomplete"));
            return true;
        }

        if (byPlayer.WorldData.EntityControls.Sneak)
            return true;

        if (be is BlockEntityEInductionFurnace entity)
            entity.OnBlockInteract(byPlayer);

        return true;
    }

    public override WorldInteraction[] GetPlacedBlockInteractionHelp(IWorldAccessor world, BlockSelection selection, IPlayer forPlayer)
    {
        var beh = MachineConstructAccess.GetBehavior(world, selection.Position);
        if (beh != null && beh.HasConstruction && !beh.IsReady)
        {
            var help = beh.GetInteractionHelp(world, forPlayer);
            if (help is { Length: > 0 })
                return help;
        }

        return _interactions;
    }

    public bool MBDoPartialSelection(IWorldAccessor world, BlockPos pos, Vec3i offset) => false;

    public bool MBOnBlockInteractStep(float secondsUsed, IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel, Vec3i offset) => false;

    public void MBOnBlockInteractStop(float secondsUsed, IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel, Vec3i offset)
    {
    }

    public bool MBOnBlockInteractCancel(float secondsUsed, IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel, EnumItemUseCancelReason cancelReason, Vec3i offset) => true;

    public ItemStack MBOnPickBlock(IWorldAccessor world, BlockPos pos, Vec3i offset)
    {
        var controllerPos = MachineConstructAccess.GetControllerPos(pos, offset);
        foreach (var bh in BlockBehaviors)
        {
            var handling = EnumHandling.PassThrough;
            var stack = bh.OnPickBlock(world, controllerPos, ref handling);
            if (handling != EnumHandling.PassThrough)
                return stack;
        }

        return OnPickBlock(world, controllerPos);
    }

    public WorldInteraction[] MBGetPlacedBlockInteractionHelp(IWorldAccessor world, BlockSelection blockSel, IPlayer forPlayer, Vec3i offset)
    {
        var sel = blockSel.Clone();
        sel.Position = MachineConstructAccess.GetControllerPos(blockSel.Position, offset);
        return GetPlacedBlockInteractionHelp(world, sel, forPlayer);
    }

    public BlockSounds MBGetSounds(IBlockAccessor blockAccessor, BlockSelection blockSel, ItemStack stack, Vec3i offset) => Sounds;

    public override bool TryPlaceBlock(IWorldAccessor world, IPlayer byPlayer, ItemStack itemstack, BlockSelection blockSel, ref string failureCode)
    {
        if (!MyMiniLib.CheckSolidFace(world.BlockAccessor, blockSel.Position, Facing.DownAll))
            return false;

        return base.TryPlaceBlock(world, byPlayer, itemstack, blockSel, ref failureCode);
    }

    public override void OnNeighbourBlockChange(IWorldAccessor world, BlockPos pos, BlockPos neibpos)
    {
        base.OnNeighbourBlockChange(world, pos, neibpos);

        if (MyMiniLib.CheckSolidFace(world.BlockAccessor, pos, Facing.DownAll))
            return;

        world.BlockAccessor.BreakBlock(pos, null);
    }

    public override void GetHeldItemInfo(ItemSlot inSlot, StringBuilder dsc, IWorldAccessor world, bool withDebugInfo)
    {
        base.GetHeldItemInfo(inSlot, dsc, world, withDebugInfo);

        var block = inSlot.Itemstack?.Block;
        if (block == null)
            return;

        dsc.AppendLine(Lang.Get("electricalprogressivebasics:Voltage") + ": " + MyMiniLib.GetAttributeInt(block, "voltage", 0) + " " + Lang.Get("electricalprogressivebasics:V"));
        dsc.AppendLine(Lang.Get("electricalprogressivebasics:Consumption") + ": " + MyMiniLib.GetAttributeFloat(block, "maxConsumption", 0) + " " + Lang.Get("electricalprogressivebasics:W"));
        dsc.AppendLine(Lang.Get("electricalprogressivebasics:WResistance") + ": " + (MyMiniLib.GetAttributeBool(block, "isolatedEnvironment", false) ? Lang.Get("electricalprogressivebasics:Yes") : Lang.Get("electricalprogressivebasics:No")));
    }
}
