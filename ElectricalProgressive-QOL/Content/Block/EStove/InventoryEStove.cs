using System;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace ElectricalProgressive.Content.Block.EStove;
public class InventoryEStove : InventorySmelting
{
    /// <summary>
    /// Тигель и металл. Еда остаётся: у неё результат плавки съедобный.
    /// </summary>
    public static bool IsMetalWork(ItemStack? stack)
    {
        var collectible = stack?.Collectible;
        if (collectible == null)
            return false;

        if (collectible is BlockSmeltingContainer or BlockSmeltedContainer)
            return true;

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


    public InventoryEStove(string inventoryID, ICoreAPI api)
      : base(inventoryID, api)
    {
      
    }

    public InventoryEStove(string className, string instanceID, ICoreAPI api)
      : base(className, instanceID, api)
    {
       
    }





    /// <summary>
    /// Автозагрузка духовки
    /// </summary>
    /// <param name="atBlockFace"></param>
    /// <param name="fromSlot"></param>
    /// <returns></returns>
    public override ItemSlot GetAutoPushIntoSlot(BlockFacing atBlockFace, ItemSlot fromSlot)
    {
        if (IsMetalWork(fromSlot?.Itemstack))
            return null!;

        if (HaveCookingContainer)
        {
            // если в слоты для готовки есть свободные, то выдаем первый из них
            for (var i = 0; i < CookingSlots.Length; i++)
            {
                if (CookingSlots[i]==null ||
                    CookingSlots[i].Empty) // слот свободен?
                {
                    return CookingSlots[i];
                }

                if (CookingSlots[i].Itemstack != null &&  // слот не пустой
                    CookingSlots[i].Itemstack.StackSize < CookingContainerMaxSlotStackSize && // в нем меньше максимального количества предметов
                    fromSlot.Itemstack!=null && // слот входящий не пустой
                    CookingSlots[i].Itemstack.Collectible.Code== fromSlot.Itemstack.Collectible.Code // предметы одинаковые
                    )
                {
                    return CookingSlots[i];
                }
            }
        }
        else
        {
            return this[1];
        }
        

        return null!;
    }

    public override bool CanContain(ItemSlot sinkSlot, ItemSlot sourceSlot)
    {
        if (IsMetalWork(sourceSlot?.Itemstack))
            return false;

        return base.CanContain(sinkSlot, sourceSlot);
    }

    protected override ItemSlot NewSlot(int i)
    {
        if (i == 1)
            return new ItemSlotEStoveInput(this, 2);

        return base.NewSlot(i);
    }



    /// <summary>
    /// Автопулл из духовки
    /// </summary>
    /// <param name="atBlockFace"></param>
    /// <returns></returns>
    public override ItemSlot GetAutoPullFromSlot(BlockFacing atBlockFace)
    {
        return this[2];
    }

}

public class ItemSlotEStoveInput : ItemSlotInput
{
    public ItemSlotEStoveInput(InventoryBase inventory, int outputSlotId) : base(inventory, outputSlotId)
    {
    }

    public override bool CanHold(ItemSlot slot)
    {
        if (InventoryEStove.IsMetalWork(slot?.Itemstack))
            return false;

        return base.CanHold(slot);
    }

    public override bool CanTakeFrom(ItemSlot sourceSlot, EnumMergePriority priority = EnumMergePriority.AutoMerge)
    {
        if (InventoryEStove.IsMetalWork(sourceSlot?.Itemstack))
            return false;

        return base.CanTakeFrom(sourceSlot, priority);
    }
}

