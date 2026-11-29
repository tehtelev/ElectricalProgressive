using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace ElectricalProgressive.Construction;

/// <summary>
/// Системный мод: регистрация ItemEConstructionBook, сетевой канал для выбора схемы книги.
/// Клиент отправляет ConstructionBookSelectPacket → сервер применяет к слоту и MarkDirty.
/// </summary>
public class ConstructionBookSystem : ModSystem
{
    public const string Channel = "epconstructbook"; // Идентификатор сетевого канала

    public override void Start(ICoreAPI api)
    {
        api.RegisterItemClass("EConstructionBook", typeof(ItemEConstructionBook));
        api.Network.RegisterChannel(Channel)
            .RegisterMessageType<ConstructionBookSelectPacket>();
    }

    public override void StartClientSide(ICoreClientAPI api)
    {
    }

    public override void StartServerSide(ICoreServerAPI api)
    {
        api.Network.GetChannel(Channel)
            .SetMessageHandler<ConstructionBookSelectPacket>(OnServerSelect);
    }

    private static void OnServerSelect(IServerPlayer player, ConstructionBookSelectPacket packet)
    {
        var slot = player.InventoryManager?.ActiveHotbarSlot;
        if (slot?.Itemstack?.Item is not ItemEConstructionBook)
            return;
        if (string.IsNullOrEmpty(packet.Code))
            return;

        var block = player.Entity.World.GetBlock(new AssetLocation(packet.Code));
        if (block == null || !HasConstructionLevels(block))
            return;

        ConstructionCatalog.SetSelected(slot.Itemstack, packet.Code);
        slot.MarkDirty();
    }

    public static void SendSelect(ICoreClientAPI capi, string code)
    {
        capi.Network.GetChannel(Channel)
            .SendPacket(new ConstructionBookSelectPacket { Code = code });
    }

    static bool HasConstructionLevels(Block block)
    {
        try
        {
            var levelsToken = block.Attributes?["construction"]?["levels"];
            if (levelsToken == null)
                return false;
            var levels = levelsToken.AsObject<ConstructionLevel[]>(null!);
            return levels is { Length: > 0 };
        }
        catch
        {
            return false;
        }
    }

}

