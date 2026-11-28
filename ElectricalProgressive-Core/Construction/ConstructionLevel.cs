using Newtonsoft.Json;
using Vintagestory.GameContent;

namespace ElectricalProgressive.Construction;

/// <summary>
/// Уровень сборки (attributes.construction.levels).
/// </summary>
public class ConstructionLevel
{
    /// <summary>Shape этапа (base / base2 / … / full). Последний — full blueprint.</summary>
    [JsonProperty("shape")]
    public string? Shape { get; set; }

    [JsonProperty("actionLangCode")]
    public string? ActionLangCode { get; set; }

    /// <summary>Ресурсы этапа. У 0-го (place) обычно пусто.</summary>
    [JsonProperty("requireStacks")]
    public ConstructionIngredient[]? RequireStacks { get; set; }

    /// <summary>
    /// Элементы модели, которые открываются на этом этапе. Точные пути листьев
    /// (от корня shape через " / ", без "/*"): тесселяция рекурсивно тянет путь
    /// предков (ShapeTesselator.cs L352-362), а формы инкрементные/обрезанные —
    /// "/*" открыл бы потомков из следующих этапов (over-show). Генерируется скриптом
    /// scripts\generateConstructionStages.py (leaf-based diff base→base2→base3→full).
    /// </summary>
    [JsonProperty("addElements")]
    public string[]? AddElements { get; set; }

    /// <summary>Элементы, которые скрываются на этом этапе (точные пути, без "/*").</summary>
    [JsonProperty("removeElements")]
    public string[]? RemoveElements { get; set; }

    /// <summary>После этапа → state=formed.</summary>
    [JsonProperty("formMachine")]
    public bool FormMachine { get; set; }

    public ConstructionStage ToConstructionStage()
    {
        return new ConstructionStage
        {
            ActionLangCode = string.IsNullOrEmpty(ActionLangCode) ? "rollers-construct" : ActionLangCode,
            RequireStacks = RequireStacks ?? System.Array.Empty<ConstructionIngredient>(),
            AddElements = AddElements ?? System.Array.Empty<string>(),
            RemoveElements = RemoveElements ?? System.Array.Empty<string>()
        };
    }
}

