using System;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace ElectricalProgressive.Content.Block.EHammer;

/// <summary>
/// Заготовка автомолота. Один удар двигает или снимает один воксель,
/// как механический молот на наковальне.
/// </summary>
public sealed class HammerWorkpiece
{
    public byte[,,] Voxels = new byte[16, 6, 16];
    public bool Active;
    public string Metal = "";
    public int RecipeId = -1;
    public int RemovedMetal;

    /// <summary>
    /// Воксели уже снятого слитка, которые ещё не легли на наковальню.
    /// Выше 6 слоёв их не кладём и пачкой в рецепт не засыпаем.
    /// </summary>
    public int IngotReserve;
    public bool FromBloom;

    /// <summary>
    /// Сколько вокселей отличалось от рецепта в момент постановки заготовки.
    /// Уже верные клетки в прогресс не входят.
    /// </summary>
    public int InitialWork;

    public int MetalCount
    {
        get
        {
            var n = 0;
            foreach (var voxel in Voxels)
            {
                if (voxel == (byte)EnumVoxelMaterial.Metal)
                    n++;
            }

            return n;
        }
    }

    public void Clear()
    {
        Voxels = new byte[16, 6, 16];
        Active = false;
        Metal = "";
        RecipeId = -1;
        RemovedMetal = 0;
        IngotReserve = 0;
        FromBloom = false;
        InitialWork = 0;
    }

    public void Read(ITreeAttribute tree)
    {
        Active = tree.GetBool("workActive");
        Metal = tree.GetString("workMetal") ?? "";
        RecipeId = tree.GetInt("workRecipeId", -1);
        RemovedMetal = tree.GetInt("workRemoved");
        IngotReserve = tree.GetInt("workIngotReserve");
        FromBloom = tree.GetBool("workFromBloom");
        InitialWork = tree.GetInt("workInitial");
        Voxels = BlockEntityAnvil.deserializeVoxels(tree.GetBytes("workVoxels"));
        if (!Active)
            Voxels = new byte[16, 6, 16];
    }

    public void Write(ITreeAttribute tree)
    {
        tree.SetBool("workActive", Active);
        tree.SetString("workMetal", Metal ?? "");
        tree.SetInt("workRecipeId", RecipeId);
        tree.SetInt("workRemoved", RemovedMetal);
        tree.SetInt("workIngotReserve", IngotReserve);
        tree.SetBool("workFromBloom", FromBloom);
        tree.SetInt("workInitial", InitialWork);
        tree.SetBytes("workVoxels", Active ? BlockEntityAnvil.serializeVoxels(Voxels) : Array.Empty<byte>());
    }

    public void Begin(ICoreAPI api, string metal, SmithingRecipe recipe, bool fromPlate, ItemIronBloom? bloom)
    {
        Metal = metal;
        RecipeId = recipe.RecipeId;
        RemovedMetal = 0;
        IngotReserve = 0;
        FromBloom = false;
        if (bloom != null && HammerSmithing.TryCreateIronBloomVoxels(bloom, ref Voxels))
            FromBloom = true;
        else if (bloom != null)
            api.Logger.Warning("Автомолот не смог взять форму железной крицы и ставит слиток.");

        if (!FromBloom)
        {
            if (fromPlate)
                ItemMetalPlate.CreateVoxels(ref Voxels);
            else
                ItemIngot.CreateVoxelsFromIngot(api, ref Voxels, metal.Equals("blistersteel", StringComparison.OrdinalIgnoreCase));
        }

        InitialWork = WorkLeft(recipe);
        Active = true;
    }

    /// <summary>
    /// Кладёт следующий слиток в тот же след, что и первый.
    /// Занятая клетка поднимает воксель вверх по своему столбцу, не в сторону.
    /// Выше шестого слоя не пишет. Возвращает, сколько вокселей не влезло.
    /// </summary>
    public int PlaceSupply(ICoreAPI api, string metal, bool fromPlate, ItemIronBloom? bloom)
    {
        var stamp = new byte[16, 6, 16];
        var stamped = bloom != null && HammerSmithing.TryCreateIronBloomVoxels(bloom, ref stamp);
        if (!stamped)
        {
            if (fromPlate)
                ItemMetalPlate.CreateVoxels(ref stamp);
            else
                ItemIngot.CreateVoxelsFromIngot(api, ref stamp,
                    metal.Equals("blistersteel", StringComparison.OrdinalIgnoreCase));
        }

        var left = 0;
        for (var x = 0; x < 16; x++)
        {
            for (var z = 0; z < 16; z++)
            {
                for (var y = 0; y < 6; y++)
                {
                    if (!Occupies(stamp[x, y, z]))
                        continue;

                    var slot = LowestEmpty(x, z);
                    if (slot < 0)
                    {
                        left++;
                        continue;
                    }

                    Voxels[x, slot, z] = stamp[x, y, z];
                }
            }
        }

        return left;
    }

    private int LowestEmpty(int x, int z)
    {
        for (var y = 0; y < 6; y++)
        {
            if (Voxels[x, y, z] == (byte)EnumVoxelMaterial.Empty)
                return y;
        }

        return -1;
    }

    private static bool Occupies(byte voxel)
    {
        return voxel == (byte)EnumVoxelMaterial.Metal || voxel == (byte)EnumVoxelMaterial.Slag;
    }

    /// <summary>
    /// Высота ковки на наковальне. Выше шести слоёв воксель не кладётся.
    /// </summary>
    public static int AnvilHeight(SmithingRecipe recipe)
    {
        if (recipe?.Voxels == null)
            return 6;

        var layers = recipe.QuantityLayers > 0 ? recipe.QuantityLayers : 6;
        return Math.Min(6, Math.Min(layers, recipe.Voxels.GetLength(1)));
    }

    public bool HasEmptyRequired(SmithingRecipe recipe) => FindEmptyRequired(recipe) != null;

    /// <summary>
    /// Один удар — один воксель в пустую клетку рецепта, в пределах высоты наковальни.
    /// </summary>
    public bool PlaceOneRequired(SmithingRecipe recipe)
    {
        var cell = FindEmptyRequired(recipe);
        if (cell == null)
            return false;

        Voxels[cell.X, cell.Y, cell.Z] = (byte)EnumVoxelMaterial.Metal;
        return true;
    }

    /// <summary>
    /// Удар ещё сдвинет шлак или лишний металл. Пустой вход тут ни при чём.
    /// </summary>
    public bool CanHit(SmithingRecipe recipe)
    {
        if (recipe?.Voxels == null)
            return false;

        var ymax = AnvilHeight(recipe);
        if (FindSpare(recipe, ymax) != null)
            return true;

        foreach (var voxel in Voxels)
        {
            if (voxel == (byte)EnumVoxelMaterial.Slag)
                return true;
        }

        return false;
    }

    public bool Hit(SmithingRecipe recipe)
    {
        if (recipe.Voxels == null)
            return false;

        var ymax = AnvilHeight(recipe);
        var spare = FindSpare(recipe, ymax);

        for (var x = 0; x < 16; x++)
        {
            for (var z = 0; z < 16; z++)
            {
                for (var y = 0; y < 6; y++)
                {
                    var require = y < ymax && recipe.Voxels[x, y, z];
                    var mat = (EnumVoxelMaterial)Voxels[x, y, z];

                    if (mat == EnumVoxelMaterial.Slag)
                    {
                        Voxels[x, y, z] = (byte)EnumVoxelMaterial.Empty;
                        return true;
                    }

                    if (require && spare != null && mat == EnumVoxelMaterial.Empty)
                    {
                        Voxels[x, y, z] = (byte)EnumVoxelMaterial.Metal;
                        Voxels[spare.X, spare.Y, spare.Z] = (byte)EnumVoxelMaterial.Empty;
                        return true;
                    }
                }
            }
        }

        if (spare == null)
            return false;

        Voxels[spare.X, spare.Y, spare.Z] = (byte)EnumVoxelMaterial.Empty;
        RemovedMetal++;
        return true;
    }

    public bool Matches(SmithingRecipe recipe)
    {
        if (recipe.Voxels == null)
            return false;

        var ymax = AnvilHeight(recipe);
        for (var x = 0; x < 16; x++)
        {
            for (var y = 0; y < ymax; y++)
            {
                for (var z = 0; z < 16; z++)
                {
                    var desired = (byte)(recipe.Voxels[x, y, z] ? EnumVoxelMaterial.Metal : EnumVoxelMaterial.Empty);
                    if (Voxels[x, y, z] != desired)
                        return false;
                }
            }
        }

        return true;
    }

    /// <summary>
    /// Доля уже исправленных клеток. Знаменатель — только те воксели,
    /// которые в начале отличались от рецепта, а не весь слиток.
    /// </summary>
    public float WorkProgress(SmithingRecipe recipe)
    {
        if (recipe?.Voxels == null)
            return 0f;

        var left = WorkLeft(recipe);
        if (InitialWork <= 0)
            InitialWork = left;
        if (left > InitialWork)
            InitialWork = left;
        if (InitialWork <= 0)
            return 1f;

        return Math.Clamp((InitialWork - left) / (float)InitialWork, 0f, 1f);
    }

    /// <summary>
    /// Клетки, которые ещё не такие, как в рецепте: пустое место слитка,
    /// лишний металл и шлак. Уже верный металл сюда не входит.
    /// </summary>
    public int WorkLeft(SmithingRecipe recipe)
    {
        if (recipe?.Voxels == null)
            return 0;

        var ymax = AnvilHeight(recipe);
        var xLim = Math.Min(16, recipe.Voxels.GetLength(0));
        var zLim = Math.Min(16, recipe.Voxels.GetLength(2));
        var left = 0;
        for (var x = 0; x < 16; x++)
        {
            for (var y = 0; y < 6; y++)
            {
                for (var z = 0; z < 16; z++)
                {
                    var inRecipe = x < xLim && z < zLim && y < ymax && recipe.Voxels[x, y, z];
                    var desired = inRecipe
                        ? (byte)EnumVoxelMaterial.Metal
                        : (byte)EnumVoxelMaterial.Empty;
                    if (Voxels[x, y, z] != desired)
                        left++;
                }
            }
        }

        return left;
    }

    public int LeftoverMetal(SmithingRecipe recipe)
    {
        var ymax = AnvilHeight(recipe);
        var leftover = RemovedMetal + IngotReserve;
        for (var x = 0; x < 16; x++)
        {
            for (var y = 0; y < 6; y++)
            {
                for (var z = 0; z < 16; z++)
                {
                    var require = y < ymax && recipe.Voxels[x, y, z];
                    if (!require && Voxels[x, y, z] == (byte)EnumVoxelMaterial.Metal)
                        leftover++;
                }
            }
        }

        return leftover;
    }

    private Vec3i? FindEmptyRequired(SmithingRecipe recipe)
    {
        if (recipe?.Voxels == null)
            return null;

        var ymax = AnvilHeight(recipe);
        var xLim = Math.Min(16, recipe.Voxels.GetLength(0));
        var zLim = Math.Min(16, recipe.Voxels.GetLength(2));
        for (var x = 0; x < xLim; x++)
        {
            for (var z = 0; z < zLim; z++)
            {
                for (var y = 0; y < ymax; y++)
                {
                    if (!recipe.Voxels[x, y, z])
                        continue;
                    if (Voxels[x, y, z] == (byte)EnumVoxelMaterial.Empty)
                        return new Vec3i(x, y, z);
                }
            }
        }

        return null;
    }

    private Vec3i? FindSpare(SmithingRecipe recipe, int ymax)
    {
        for (var y = 5; y >= 0; y--)
        {
            for (var z = 0; z < 16; z++)
            {
                for (var x = 0; x < 16; x++)
                {
                    var require = y < ymax && recipe.Voxels[x, y, z];
                    if (!require && Voxels[x, y, z] == (byte)EnumVoxelMaterial.Metal)
                        return new Vec3i(x, y, z);
                }
            }
        }

        return null;
    }
}
