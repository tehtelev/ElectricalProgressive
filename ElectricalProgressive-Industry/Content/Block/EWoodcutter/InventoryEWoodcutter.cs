using ElectricalProgressive.Content.Gui;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace ElectricalProgressive.Content.Block.EWoodcutter;

public class InventoryEWoodcutter : InventoryGeneric, ISlotProvider
{
    public const int SeedSlot = 0;
    public const int OutputSlotCount = 10;
    public const int TotalSlots = 1 + OutputSlotCount;

    public ItemSlot[] Slots => slots;

    public InventoryEWoodcutter(ICoreAPI api)
        : base(TotalSlots, "InvEWoodcutter-tmp", api)
    {
    }

    public override bool CanContain(ItemSlot sinkSlot, ItemSlot sourceSlot)
    {
        var slotId = GetSlotId(sinkSlot);
        if (slotId == -1 || sourceSlot?.Itemstack == null)
            return false;

        if (slotId == SeedSlot)
        {
            if (sourceSlot.Itemstack.Collectible is not ItemTreeSeed itemTreeSeed)
                return false;

            var type = itemTreeSeed.Variant["type"];
            return type switch
            {
                _ => true,
            };
        }

        return true;
    }

    public override ItemSlot? GetAutoPushIntoSlot(BlockFacing atBlockFace, ItemSlot? fromSlot)
    {
        if (fromSlot is null || fromSlot.Empty)
            return null;

        if (fromSlot.Itemstack.Collectible is not ItemTreeSeed)
            return null;

        if (Slots[SeedSlot].Empty)
            return Slots[SeedSlot];

        var isCollectableEquals = Slots[SeedSlot].Itemstack.Collectible.Equals(
            Slots[SeedSlot].Itemstack,
            fromSlot.Itemstack,
            GlobalConstants.IgnoredStackAttributes);
        if (isCollectableEquals && Slots[SeedSlot].GetRemainingSlotSpace(fromSlot.Itemstack) > 0)
            return Slots[SeedSlot];

        return null;
    }

    public override ItemSlot GetAutoPullFromSlot(BlockFacing atBlockFace)
    {
        for (var i = 1; i < Slots.Length; i++)
        {
            var slot = Slots[i];
            if (!slot.Empty)
                return slot;
        }

        return null!;
    }

    public override void ToTreeAttributes(ITreeAttribute tree)
    {
        base.ToTreeAttributes(tree);
        ResolveBlocksOrItems();
    }

    protected override ItemSlot NewSlot(int slotId)
    {
        var slot = base.NewSlot(slotId);
        slot.BackgroundIcon = slotId == SeedSlot ? MachineSlotIcons.Sapling : MachineSlotIcons.Log;
        return slot;
    }
}
