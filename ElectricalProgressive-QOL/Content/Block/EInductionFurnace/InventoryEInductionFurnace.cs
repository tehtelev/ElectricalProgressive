using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace ElectricalProgressive.Content.Block.EInductionFurnace;

/// <summary>
/// Слот 1 — только тигель. Слоты готовки — только металл. Топливо и еда не принимаются.
/// </summary>
public class InventoryEInductionFurnace : InventorySmelting
{
    public InventoryEInductionFurnace(string inventoryID, ICoreAPI api)
        : base(inventoryID, api)
    {
    }

    public InventoryEInductionFurnace(string className, string instanceID, ICoreAPI api)
        : base(className, instanceID, api)
    {
    }

    public static bool IsCrucible(ItemStack? stack)
    {
        return stack?.Collectible is BlockSmeltingContainer or BlockSmeltedContainer;
    }

    public static bool IsMetalCharge(ItemStack? stack)
    {
        var collectible = stack?.Collectible;
        if (collectible == null || collectible is BlockSmeltingContainer or BlockSmeltedContainer)
            return false;

        if (IsMetalProduct(collectible))
            return true;

        var smelted = collectible.CombustibleProps?.SmeltedStack?.ResolvedItemstack?.Collectible;
        if (smelted == null || smelted.NutritionProps != null)
            return false;

        return IsMetalProduct(smelted);
    }

    static bool IsMetalProduct(CollectibleObject collectible)
    {
        var part = collectible.FirstCodePart();
        return part is "ingot" or "metalbit" or "nugget" or "crucible";
    }

    public override bool CanContain(ItemSlot sinkSlot, ItemSlot sourceSlot)
    {
        var slotId = GetSlotId(sinkSlot);
        if (slotId <= 0 || slotId == 2)
            return false;

        if (slotId == 1)
            return IsCrucible(sourceSlot?.Itemstack);

        if (slotId >= 3)
            return IsMetalCharge(sourceSlot?.Itemstack) && base.CanContain(sinkSlot, sourceSlot);

        return false;
    }

    protected override ItemSlot NewSlot(int i)
    {
        if (i == 1)
            return new ItemSlotEInductionFurnaceInput(this, 2);

        return base.NewSlot(i);
    }

    public override ItemSlot GetAutoPushIntoSlot(BlockFacing atBlockFace, ItemSlot fromSlot)
    {
        var stack = fromSlot?.Itemstack;
        if (stack == null)
            return null!;

        if (IsCrucible(stack))
        {
            var sink = this[1];
            if (sink.Empty)
                return sink;

            if (sink.Itemstack.Collectible.Code == stack.Collectible.Code &&
                sink.Itemstack.StackSize < sink.MaxSlotStackSize)
                return sink;

            return null!;
        }

        if (!IsMetalCharge(stack) || !HaveCookingContainer)
            return null!;

        for (var i = 0; i < CookingSlots.Length; i++)
        {
            var slot = CookingSlots[i];
            if (slot == null)
                continue;

            if (slot.Empty)
                return slot;

            if (slot.Itemstack != null &&
                slot.Itemstack.StackSize < CookingContainerMaxSlotStackSize &&
                slot.Itemstack.Collectible.Code == stack.Collectible.Code)
                return slot;
        }

        return null!;
    }

    public override ItemSlot GetAutoPullFromSlot(BlockFacing atBlockFace)
    {
        return this[2];
    }
}

public class ItemSlotEInductionFurnaceInput : ItemSlotInput
{
    public ItemSlotEInductionFurnaceInput(InventoryBase inventory, int outputSlotId)
        : base(inventory, outputSlotId)
    {
    }

    public override bool CanHold(ItemSlot slot)
    {
        return InventoryEInductionFurnace.IsCrucible(slot?.Itemstack);
    }

    public override bool CanTakeFrom(ItemSlot sourceSlot, EnumMergePriority priority = EnumMergePriority.AutoMerge)
    {
        return InventoryEInductionFurnace.IsCrucible(sourceSlot?.Itemstack);
    }
}
