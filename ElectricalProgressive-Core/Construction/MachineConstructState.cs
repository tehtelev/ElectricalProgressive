using System;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace ElectricalProgressive.Construction;

/// <summary>
/// Состояние сборки: уровни, стадии, конфигурация, IsFormed/IsIncomplete.
/// Вынесен из BEBehaviorMachineConstruct для устранения дублирования (~250 строк).
/// </summary>
public class MachineConstructState
{
    /// <summary>Ключ variant-поля состояния блока (по умолчанию "state").</summary>
    public const string StateKey = "state";

    /// <summary>Значение variant для incomplete-состояния.</summary>
    public const string IncompleteStateValue = "incomplete";

    /// <summary>Значение variant для formed-состояния.</summary>
    public const string FormedStateValue = "formed";

    private readonly ICoreAPI _api;
    private readonly BlockEntity _be;

    public RightClickConstruction? Rcc { get; set; }
    public ConstructionLevel[]? Levels { get; set; }
    public bool Forming { get; set; }
    public string StateVariant { get; set; } = "state";
    public string IncompleteState { get; set; } = "incomplete";
    public string FormedState { get; set; } = "formed";
    public string? BlueprintShape { get; set; }
    public ITreeAttribute? PendingTree { get; set; }

    /// <summary>Incomplete: BE не должен дорисовывать свой default shape.</summary>
    public bool IsRenderingBlueprint => HasConstruction && !IsReady && !IsFormed;

    private void EnsureInitialized()
    {
        if (!_initialized)
        {
            InitFromBlockAttributesCore();
            _initialized = true;
        }
    }

    public bool IsFormed
    {
        get
        {
            EnsureInitialized();
            if (_be.Block?.Variant == null)
                return false;
            if (!_be.Block.Variant.ContainsKey(StateVariant))
                return Rcc != null && IsConstructionComplete;
            var state = _be.Block.Variant[StateVariant];
            // lit — тот же собранный генератор, только со светом. Иначе ExchangeBlock гасит IsFormed.
            return state == FormedState || state == "lit";
        }
    }

    public bool IsIncomplete
    {
        get
        {
            EnsureInitialized();
            if (_be.Block?.Variant == null || !_be.Block.Variant.ContainsKey(StateVariant))
                return !IsConstructionComplete;
            return _be.Block.Variant[StateVariant] == IncompleteState;
        }
    }

    public bool IsConstructionComplete
    {
        get
        {
            EnsureInitialized();
            return IsFormed || (Rcc?.Stages != null && Rcc.CurrentCompletedStage >= Rcc.Stages.Length - 1);
        }
    }

    public bool IsReady => IsFormed || IsConstructionComplete;

    public bool HasConstruction
    {
        get
        {
            EnsureInitialized();
            return Levels is { Length: > 0 } || Rcc != null;
        }
    }

    /// <summary>Создаёт состояние из атрибутов блока. Инициализацию откладывает до первого обращения к данным.</summary>
    public static MachineConstructState CreateFromBlockAttributes(BlockEntity be, ICoreAPI api)
    {
        return new MachineConstructState(api, be);
    }

    /// <summary>Инициализирует из атрибутов блока (вызывать из Initialize).</summary>
    public void InitFromBlockAttributes()
    {
        if (_initialized)
            return;
        _initialized = true;
        InitFromBlockAttributesCore();
    }

    private bool _initialized;

    private MachineConstructState(ICoreAPI api, BlockEntity be)
    {
        _api = api;
        _be = be;
    }

    private void InitFromBlockAttributesCore()
    {
        _initialized = true;  // ставим до любого обращения к геттерам — они вызывают EnsureInitialized() → рекурсия

        var conf = _be.Block?.Attributes?["construction"];
        if (conf == null || !conf.KeyExists("levels"))
            return;

        StateVariant = conf["stateVariant"].AsString("state");
        IncompleteState = conf["incompleteState"].AsString("incomplete");
        FormedState = conf["formedState"].AsString("formed");
        if (conf.KeyExists("blueprintShape"))
            BlueprintShape = conf["blueprintShape"].AsString(null);

        Levels = conf["levels"].AsObject<ConstructionLevel[]>(null!);
        if (Levels == null || Levels.Length == 0)
            return;

        PatchLevelShapesFromJson(conf["levels"], Levels);

        if (IsFormed)
            return;

        // Api may be null before Initialize — defer Rcc creation
        if (_api == null)
            return;

        var stages = new ConstructionStage[Levels.Length];
        for (var i = 0; i < Levels.Length; i++)
            stages[i] = Levels[i]?.ToConstructionStage() ?? new ConstructionStage();

        Rcc = new RightClickConstruction();
        Rcc.LateInit(stages, _api, () => _be.Pos.ToVec3d(),
            "MachineConstruct " + _be.Block.Code);

        // Применяем сохранённое дерево из FromTreeAttributes (вызванного ДО Initialize)
        if (PendingTree != null && Rcc != null)
        {
            Rcc.FromTreeAttributes(PendingTree);
            PendingTree = null;
        }
    }

    private static void PatchLevelShapesFromJson(JsonObject levelsToken, ConstructionLevel[] levels)
    {
        try
        {
            var arr = levelsToken.AsArray();
            if (arr == null || arr.Length == 0)
                return;

            var n = Math.Min(arr.Length, levels.Length);
            for (var i = 0; i < n; i++)
            {
                var el = arr[i];
                if (el == null || !el.KeyExists("shape"))
                    continue;
                var s = el["shape"].AsString(null);
                if (string.IsNullOrEmpty(s))
                    continue;
                levels[i] ??= new ConstructionLevel();
                levels[i].Shape = s;
            }
        }
        catch
        {
            // AsObject fields remain
        }
    }

    public int VisualStageKey(int revealedStages)
    {
        EnsureInitialized();
        if (Rcc == null)
            return Math.Max(revealedStages, CountMaterialStagesCompleted());
        var rcc = Rcc.CurrentCompletedStage;
        return Math.Max(revealedStages, Math.Max(rcc, CountMaterialStagesCompleted()));
    }

    public int RenderStageIndex(int revealedStages)
    {
        EnsureInitialized();
        if (Levels == null || Levels.Length == 0)
            return 0;
        var idx = Math.Max(Rcc?.CurrentCompletedStage ?? -1, revealedStages);
        return GameMath.Clamp(idx, 0, Levels.Length - 1);
    }

    public bool ShouldFormMachineNow()
    {
        EnsureInitialized();
        if (Levels == null || Rcc == null)
            return IsConstructionComplete;

        var stage = Rcc.CurrentCompletedStage;
        if (stage < 0 || stage >= Levels.Length)
            return IsConstructionComplete;

        if (Levels[stage].FormMachine)
            return true;

        return stage >= Levels.Length - 1 && IsConstructionComplete;
    }

    public WorldInteraction[]? GetInteractionHelp(IWorldAccessor world, IPlayer forPlayer)
    {
        // Before Initialize: Rcc is null → return null (same as original)
        if (Rcc == null)
            return null;
        EnsureInitialized();
        if (IsConstructionComplete || IsFormed)
            return null;
        return Rcc.GetInteractionHelp(world, forPlayer);
    }

    private static bool LevelHasMaterials(ConstructionLevel? level)
        => level?.RequireStacks is { Length: > 0 };

    public int CountMaterialStagesCompleted()
    {
        EnsureInitialized();
        if (Rcc?.Stages == null || Levels == null)
            return 0;

        var max = Math.Min(Rcc.CurrentCompletedStage, Levels.Length - 1);
        if (max < 0)
            return 0;

        var count = 0;
        for (var i = 0; i <= max; i++)
        {
            if (LevelHasMaterials(Levels[i]))
                count++;
        }

        return count;
    }
}
