using ElectricalProgressive.RecipeSystem.Recipe;

namespace ElectricalProgressive.RecipeSystem.Recipe;

public class CrusherRecipe : BaseMultiRecipe<CrusherRecipe>
{
    /// <summary>
    /// Из выходов выбирается ровно один. Chance — вес, а не независимый шанс.
    /// </summary>
    public bool PickWeighted;

    protected override CrusherRecipe CreateInstance() => new();

    public override CrusherRecipe Clone()
    {
        var clone = base.Clone();
        clone.PickWeighted = PickWeighted;
        return clone;
    }
}