using System;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace ElectricalProgressive.Content.Block.EHammer;

/// <summary>
/// Проверки ковки, которыми пользуется автомолот.
/// </summary>
public static class HammerSmithing
{
    public const int VoxelsPerIngot = 42;
    public const int BitsPerIngot = 20;

    public static bool IsIngot(ItemStack? stack)
    {
        var path = stack?.Collectible?.Code?.Path;
        return path != null && path.StartsWith("ingot-", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsIngotRecipe(SmithingRecipe? recipe)
    {
        if (recipe == null)
            return false;

        var path = recipe.Ingredient?.Code?.Path;
        if (!string.IsNullOrEmpty(path) &&
            path.StartsWith("ingot", StringComparison.OrdinalIgnoreCase))
            return true;

        return IsIngot(recipe.Ingredient?.ResolvedItemStack);
    }

    public static bool IsWorkableInput(ItemStack? stack)
    {
        if (!IsIngot(stack) || stack!.Collectible is ItemWorkItem)
            return false;
        return stack.Collectible.GetCollectibleInterface<IAnvilWorkable>() != null;
    }

    public static int CountRecipeVoxels(SmithingRecipe recipe)
    {
        if (recipe?.Voxels == null)
            return 0;
        var n = 0;
        foreach (var voxel in recipe.Voxels)
        {
            if (voxel)
                n++;
        }
        return n;
    }

    public static string ProductKey(SmithingRecipe? recipe)
    {
        var output = recipe?.Output?.ResolvedItemstack?.Collectible?.Code;
        if (output == null)
            return "";

        var metal = recipe!.Ingredient?.ResolvedItemStack?.Collectible?.LastCodePart();
        var path = output.Path;
        if (!string.IsNullOrEmpty(metal) &&
            path.EndsWith("-" + metal, StringComparison.OrdinalIgnoreCase))
            path = path[..^(metal.Length + 1)];

        return output.Domain + ":" + path;
    }
}
