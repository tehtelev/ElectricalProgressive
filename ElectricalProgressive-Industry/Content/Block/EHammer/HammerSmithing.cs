using System;
using System.Reflection;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace ElectricalProgressive.Content.Block.EHammer;

/// <summary>
/// Проверки ковки, которыми пользуется автомолот.
/// </summary>
public static class HammerSmithing
{
    public const int VoxelsPerIngot = 42;
    public const int VoxelsPerPlate = 81;
    public const int BitsPerIngot = 20;

    public static bool IsIngot(ItemStack? stack)
    {
        var path = stack?.Collectible?.Code?.Path;
        return path != null && path.StartsWith("ingot-", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Пластина на наковальне — та же ковка, что и слиток, но 9×9 вокселей.
    /// </summary>
    public static bool IsPlate(ItemStack? stack)
    {
        var path = stack?.Collectible?.Code?.Path;
        return path != null && path.StartsWith("metalplate-", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsIronBloom(ItemStack? stack)
    {
        var path = stack?.Collectible?.Code?.Path;
        return path != null &&
               (path.Equals("ironbloom", StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith("ironbloom-", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Стальная крица в ванили — слиток пузырчатой стали.
    /// </summary>
    public static bool IsBlisterSteel(ItemStack? stack)
    {
        var path = stack?.Collectible?.Code?.Path;
        return path != null && path.Equals("ingot-blistersteel", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsBloom(ItemStack? stack) => IsIronBloom(stack) || IsBlisterSteel(stack);

    public static bool IsWorkMetal(ItemStack? stack) => IsIngot(stack) || IsPlate(stack) || IsIronBloom(stack);

    /// <summary>
    /// Металл заготовки. У железной крицы это iron, не ironbloom.
    /// </summary>
    public static string WorkMetal(ItemStack stack)
        => IsIronBloom(stack) ? "iron" : stack.Collectible.LastCodePart();

    public static int VoxelCount(ItemStack? stack)
        => IsPlate(stack) ? VoxelsPerPlate : VoxelsPerIngot;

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

    /// <summary>
    /// Рецепт, который выдаёт ровно ту стопку, что уже лежит во входе.
    /// Пластину в ту же пластину не куём.
    /// </summary>
    public static bool OutputIsInput(SmithingRecipe? recipe, ItemStack? stack)
    {
        var output = recipe?.Output?.ResolvedItemstack?.Collectible?.Code;
        var input = stack?.Collectible?.Code;
        return output != null && input != null && output.Equals(input);
    }

    /// <summary>
    /// Форма крицы живёт в приватном методе ванили: там же гарантия,
    /// что металла хватит на слиток.
    /// </summary>
    public static bool TryCreateIronBloomVoxels(ItemIronBloom bloom, ref byte[,,] voxels)
    {
        var method = typeof(ItemIronBloom).GetMethod(
            "CreateVoxelsFromIronBloom",
            BindingFlags.Instance | BindingFlags.NonPublic);
        if (method == null)
            return false;

        try
        {
            var args = new object[] { voxels };
            method.Invoke(bloom, args);
            if (args[0] is not byte[,,] made)
                return false;

            voxels = made;
            return true;
        }
        catch (TargetInvocationException)
        {
            return false;
        }
    }

    /// <summary>
    /// Рецепт этой заготовки: слиток или пластина того же металла,
    /// а для железа ещё и железная крица.
    /// </summary>
    public static bool IsRecipeForWork(SmithingRecipe? recipe, string metal)
    {
        if (recipe == null || string.IsNullOrEmpty(metal))
            return false;

        var path = recipe.Ingredient?.Code?.Path
                   ?? recipe.Ingredient?.ResolvedItemStack?.Collectible?.Code?.Path;
        if (string.IsNullOrEmpty(path))
            return false;

        if (metal.Equals("iron", StringComparison.OrdinalIgnoreCase) &&
            (path.Equals("ironbloom", StringComparison.OrdinalIgnoreCase) ||
             path.StartsWith("ironbloom-", StringComparison.OrdinalIgnoreCase)))
            return true;

        return path.Equals(metal, StringComparison.OrdinalIgnoreCase) ||
               path.EndsWith("-" + metal, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsWorkableInput(ItemStack? stack)
    {
        if (!IsWorkMetal(stack) || stack!.Collectible is ItemWorkItem)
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

    /// <summary>
    /// Энергия ковки и кусочки, которые вернутся в конце.
    /// Нагрев до 900° сюда не входит: он зависит от температуры заготовки.
    /// </summary>
    public static void CraftCost(ICoreAPI api, SmithingRecipe recipe, ItemStack input, out int energy, out int bits)
    {
        energy = 0;
        bits = 0;
        if (api == null || recipe?.Voxels == null || input?.Collectible == null)
            return;

        var metal = WorkMetal(input);
        var work = new HammerWorkpiece();
        work.Begin(api, metal, recipe, IsPlate(input), input.Collectible as ItemIronBloom);

        var ymax = HammerWorkpiece.AnvilHeight(recipe);
        var xLim = Math.Min(16, recipe.Voxels.GetLength(0));
        var zLim = Math.Min(16, recipe.Voxels.GetLength(2));
        var slag = 0;
        var metalCount = 0;
        var metalInPlace = 0;
        var required = 0;

        for (var x = 0; x < 16; x++)
        {
            for (var y = 0; y < 6; y++)
            {
                for (var z = 0; z < 16; z++)
                {
                    var mat = work.Voxels[x, y, z];
                    if (mat == (byte)EnumVoxelMaterial.Slag)
                        slag++;
                    if (mat == (byte)EnumVoxelMaterial.Metal)
                        metalCount++;

                    var inRecipe = x < xLim && z < zLim && y < ymax && recipe.Voxels[x, y, z];
                    if (!inRecipe)
                        continue;

                    required++;
                    if (mat == (byte)EnumVoxelMaterial.Metal)
                        metalInPlace++;
                }
            }
        }

        var spare = metalCount - metalInPlace;
        var needed = Math.Max(0, required - metalCount);
        // Постановка заготовки уже тратит один удар. Если она сразу совпала,
        // следующий заход только забирает изделие и тоже стоит удар.
        var ticks = work.Matches(recipe) ? 2 : 1 + slag + spare + needed;
        energy = ticks * BlockEntityEHammer.EnergyPerHit;

        var perPiece = VoxelCount(input);
        var extraPieces = needed == 0 ? 0 : (needed + perPiece - 1) / perPiece;
        var leftover = metalCount + extraPieces * perPiece - required;
        if (leftover < 0)
            leftover = 0;

        bits = leftover * BitsPerIngot / VoxelsPerIngot;
    }

    /// <summary>
    /// Кусочки того же металла. У пузырчатой стали это кусочки стали.
    /// </summary>
    public static ItemStack? MakeBits(IWorldAccessor world, ItemStack source, int count)
    {
        if (world == null || source?.Collectible == null || count <= 0)
            return null;

        var metal = WorkMetal(source);
        if (metal.Equals("blistersteel", StringComparison.OrdinalIgnoreCase))
            metal = "steel";

        var item = world.GetItem(new AssetLocation("game:metalbit-" + metal));
        if (item == null || item.IsMissing)
            return null;

        return new ItemStack(item, count);
    }
}
