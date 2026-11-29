using System;
using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace ElectricalProgressive.Construction;

/// <summary>
/// Трекер материалов: _consumedMaterials, дропы, ResolveMaterialsFromStages.
/// Вынесен из BEBehaviorMachineConstruct (~180 строк).
/// </summary>
public class MachineConstructMaterialTracker
{
    private readonly ICoreAPI _api;
    private readonly BlockEntity _be;

    /// <summary>Конфигурация уровня сборки (brokenDropsRatio, fill colors).</summary>
    public float BrokenDropsRatio { get; set; } = 1f;
    public byte FillR { get; set; } = 75;
    public byte FillG { get; set; } = 135;
    public byte FillB { get; set; } = 190;
    public byte FillA { get; set; } = 255;

    /// <summary>Список потреблённых материалов (для дропов).</summary>
    public List<ItemStack> ConsumedMaterials { get; } = new();

    /// <summary>Создаёт трекер из блока.</summary>
    public static MachineConstructMaterialTracker Create(BlockEntity be, ICoreAPI api) => new(be, api);

    private MachineConstructMaterialTracker(BlockEntity be, ICoreAPI api)
    {
        _be = be;
        _api = api;
    }

    /// <summary>Заменяет список потреблённых материалов (вызывается при form).</summary>
    public void ReplaceConsumedMaterials(IEnumerable<ItemStack> materials)
    {
        ConsumedMaterials.Clear();
        foreach (var s in materials)
        {
            if (s is { StackSize: > 0 })
                ConsumedMaterials.Add(s.Clone());
        }
    }

    /// <summary>Записывает материалы текущего завершённого этапа в ConsumedMaterials.</summary>
    public void RecordMaterialsForCompletedStage(int stageIndex, MachineConstructState state)
    {
        if (state.Rcc?.Stages == null || _api == null)
            return;
        if (stageIndex < 0 || stageIndex >= state.Rcc.Stages.Length)
            return;
        AppendResolvedMaterials(state.Rcc.Stages[stageIndex]?.RequireStacks, ConsumedMaterials, state.Rcc);
    }

    /// <summary>Пересобирает ConsumedMaterials из всех этапов.</summary>
    public void RebuildConsumedMaterialsFromStages(MachineConstructState state)
    {
        ConsumedMaterials.Clear();
        foreach (var s in ResolveMaterialsFromStages(state))
        {
            if (s is { StackSize: > 0 })
                ConsumedMaterials.Add(s.Clone());
        }
    }

    private void AppendResolvedMaterials(ConstructionIngredient[]? ingredients, List<ItemStack> target, RightClickConstruction rcc)
    {
        if (ingredients == null || ingredients.Length == 0 || _api == null)
            return;

        foreach (var ing in ingredients)
        {
            if (ing == null)
                continue;

            var toResolve = ing.Clone();
            if (!string.IsNullOrEmpty(ing.StoreWildCard) &&
                rcc?.StoredWildCards != null &&
                rcc.StoredWildCards.TryGetValue(ing.StoreWildCard, out var wild) &&
                toResolve.Code != null)
            {
                toResolve.Code.Path = toResolve.Code.Path.Replace("*", wild);
            }

            if (rcc?.StoredWildCards != null)
            {
                foreach (var kv in rcc.StoredWildCards)
                    toResolve.FillPlaceHolder(kv.Key, kv.Value);
            }

            if (!toResolve.Resolve(_api.World, "MachineConstruct drop material"))
                continue;

            var stack = toResolve.ResolvedItemStack?.Clone();
            if (stack is { StackSize: > 0 })
                target.Add(stack);
        }
    }

    public ItemStack[] GetMaterialDrops(MachineConstructState state)
    {
        IEnumerable<ItemStack> source;
        if (ConsumedMaterials.Count > 0)
            source = ConsumedMaterials;
        else if (state.Rcc != null && !state.IsFormed)
            source = ResolveMaterialsFromStages(state);
        else if (state.IsFormed && state.Levels != null)
            source = ResolveAllLevelMaterials(state);
        else
            return Array.Empty<ItemStack>();

        var list = new List<ItemStack>();
        var rand = _api?.World.Rand;
        foreach (var s in source)
        {
            if (s is not { StackSize: > 0 })
                continue;

            var drop = s.Clone();
            if (BrokenDropsRatio < 1f && rand != null)
            {
                drop.StackSize = GameMath.RoundRandom(rand, drop.StackSize * BrokenDropsRatio);
                if (drop.StackSize <= 0)
                    continue;
            }

            list.Add(drop);
        }

        return list.ToArray();
    }

    private List<ItemStack> ResolveMaterialsFromStages(MachineConstructState state)
    {
        var result = new List<ItemStack>();
        if (state.Rcc?.Stages == null || _api == null)
            return result;

        var max = state.Rcc.CurrentCompletedStage;
        if (max < 0)
            return result;

        for (var i = 0; i <= max && i < state.Rcc.Stages.Length; i++)
            AppendResolvedMaterials(state.Rcc.Stages[i]?.RequireStacks, result, state.Rcc);

        return result;
    }

    private List<ItemStack> ResolveAllLevelMaterials(MachineConstructState state)
    {
        var result = new List<ItemStack>();
        if (state.Levels == null || _api == null)
            return result;

        foreach (var level in state.Levels)
            AppendResolvedMaterials(level?.RequireStacks, result, null!); // no rcc for all levels

        return result;
    }
}
