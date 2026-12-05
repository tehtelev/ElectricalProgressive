using ElectricalProgressive.Construction;
using ElectricalProgressive.Utils;
using System;
using System.Collections.Generic;
using System.IO;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace ElectricalProgressive.Content.Block.EInductionFurnace;

enum EnumIndFurnacePacket
{
    OpenGui = 5001,
    CloseGui = 5002
}

public class BlockEntityEInductionFurnace : BlockEntityContainer
{
    public const float MaxTemperature = 1550f; // ограничение до железа

    // Индукция греет шихту и доводит плавку быстрее обычного горна.
    public const float MeltSpeed = 4f;

    // Верх хромовой пластины Cube8 над железной Cube9, центр колец: воксель (16, 7.4, 0).
    internal const float CrucibleRestY = 7.4f / 16f;

    // Тигель в форме ~5 вокселей. 1.3 оставляет около вокселя поля до края площадки.
    internal const float CrucibleScale = 1.3f;

    internal readonly InventoryEInductionFurnace inventory;
    GuiDialogEInductionFurnace? _clientDialog;
    long _tickId;
    long _syncId;
    bool _animOn;
    bool _poweredVisual;

    MeshData? _mesh;
    Shape? _resultingShape;
    FurnaceCrucibleRenderer? _crucibleRenderer;

    public float FurnaceTemperature = 20f;
    public float CookingTime;

    public BlockEntityEInductionFurnace()
    {
        inventory = new InventoryEInductionFurnace(null!, null!);
        inventory.SlotModified += OnSlotModified;
    }

    public override InventoryBase Inventory => inventory;
    public override string InventoryClassName => "eindfurnace";
    public string DialogTitle => Lang.Get("electricalprogressiveqol:eindfurnace-title-gui");

    public BEBehaviorElectricalProgressive? ElectricalProgressive => GetBehavior<BEBehaviorElectricalProgressive>();
    BlockEntityAnimationUtil? Anim => GetBehavior<BEBehaviorAnimatable>()?.animUtil;

    public int MaxConsumption { get; private set; }
    public ItemStack? InputStack => inventory[1].Itemstack;
    public ItemStack? OutputStack => inventory[2].Itemstack;

    public override void Initialize(ICoreAPI api)
    {
        base.Initialize(api);
        inventory.pos = Pos;
        inventory.LateInitialize(InventoryClassName + "-" + Pos.X + "/" + Pos.Y + "/" + Pos.Z, api);
        MaxConsumption = MyMiniLib.GetAttributeInt(Block, "maxConsumption", 400);

        _poweredVisual = Block.Variant["state"] == "enabled";
        if (api is ICoreClientAPI capi)
        {
            InitAnimator();
            UpdateWorkingAnim();
            _crucibleRenderer = new FurnaceCrucibleRenderer(capi, this);
            capi.Event.RegisterRenderer(_crucibleRenderer, EnumRenderStage.Opaque, "eindfurnace-crucible");
            UpdateCrucibleRenderer();
        }

        _tickId = RegisterGameTickListener(OnFurnaceTick, 250);
        _syncId = RegisterGameTickListener(OnHalfSecond, 500);
        ApplyMoistureProtection();
    }

    // Уже стоящие печи хранят isolatedEnvironment в сохранении. Поднимаем флаг, не сбрасывая выгорание.
    void ApplyMoistureProtection()
    {
        var electricity = ElectricalProgressive;
        var parts = electricity?.AllEparams;
        if (parts == null)
            return;

        var changed = false;
        foreach (var part in parts)
        {
            if (part == null || part.isolatedEnvironment)
                continue;

            part.isolatedEnvironment = true;
            changed = true;
        }

        if (!changed)
            return;

        var copy = new EParams[parts.Length];
        Array.Copy(parts, copy, parts.Length);
        electricity!.AllEparams = copy;
    }

    void OnSlotModified(int slotid)
    {
        if (Api == null)
            return;

        MarkDirty();
        if (Api.Side == EnumAppSide.Client)
        {
            UpdateCrucibleRenderer();
            if (_clientDialog != null)
                SetDialogValues(_clientDialog.Attributes);
        }
    }

    public bool IsAssembled
    {
        get
        {
            var construct = GetBehavior<BEBehaviorMachineConstruct>();
            if (construct != null && construct.HasConstruction)
                return construct.IsReady;

            return Block?.Variant?["state"] != "incomplete";
        }
    }

    void OnFurnaceTick(float dt)
    {
        if (!IsAssembled)
        {
            if (Api.Side == EnumAppSide.Client)
                _crucibleRenderer?.Clear();
            return;
        }

        if (Api.Side == EnumAppSide.Client)
        {
            UpdateWorkingAnim();
            UpdateCrucibleRenderer();
            return;
        }

        if (Block.Variant["state"] == "burned")
            return;

        // Ваниль плавит руду в крицу. У крицы нет точки плавления, форма слитка её не отдаёт,
        // а формы инструментов не находят предмет. В этой печи это жидкое железо.
        CastIronInsteadOfBloom();

        var beh = GetBehavior<BEBehaviorEInductionFurnace>();
        if (beh == null)
            return;

        var powered = beh.PowerSetting > 0;
        var target = MaxConsumption > 0 ? beh.PowerSetting / (float)MaxConsumption * MaxTemperature : 20f;
        if (powered)
            FurnaceTemperature = ChangeTemperature(FurnaceTemperature, target, dt * MeltSpeed);
        else
            FurnaceTemperature = ChangeTemperature(FurnaceTemperature, 20f, dt);

        if (CanHeatInput())
            HeatInput(dt);
        else
            CookingTime = 0;

        if (CanHeatOutput())
            HeatOutput(dt);

        if (CanSmeltInput() && CookingTime > MaxCookingTime())
            SmeltItems();

        if (powered == _poweredVisual)
            return;

        _poweredVisual = powered;
        var next = Api.World.GetBlock(Block.CodeWithVariant("state", powered ? "enabled" : "disabled"));
        if (next != null && next.BlockId != Block.BlockId)
            Api.World.BlockAccessor.ExchangeBlock(next.BlockId, Pos);
        MarkDirty(true);
    }

    void OnHalfSecond(float dt)
    {
        if (Api.Side != EnumAppSide.Server)
            return;

        // Пока тигель внутри, клиент должен видеть остывание, а не последнюю белую температуру.
        if (GetBehavior<BEBehaviorEInductionFurnace>()?.PowerSetting > 0 || VisibleCrucible() != null)
            MarkDirty();
    }

    public bool CanHeat()
    {
        return Block.Variant["state"] != "burned" && (CanHeatInput() || CanHeatOutput());
    }

    public bool CanHeatInput()
    {
        if (InputStack?.Collectible is BlockSmeltedContainer)
            return true;

        return InputStack?.Collectible is BlockSmeltingContainer && HasCharge();
    }

    public bool CanHeatOutput()
    {
        return OutputStack?.Collectible is BlockSmeltedContainer;
    }

    public bool CanSmeltInput()
    {
        if (InputStack?.Collectible is not BlockSmeltingContainer)
            return false;

        InputStack.Collectible.OnSmeltAttempt(inventory);
        var props = InputStack.Collectible.GetCombustibleProperties(Api.World, InputStack, null);
        return InputStack.Collectible.CanSmelt(Api.World, inventory, inventory[1].Itemstack, inventory[2].Itemstack)
            && (props == null || !props.RequiresContainer);
    }

    bool HasCharge()
    {
        var slots = inventory.CookingSlots;
        if (slots == null)
            return false;

        for (var i = 0; i < slots.Length; i++)
        {
            if (slots[i]?.Itemstack != null)
                return true;
        }

        return false;
    }

    float ChargeTemperature
    {
        get
        {
            if (HasCharge())
            {
                var found = false;
                var lowest = 0f;
                var slots = inventory.CookingSlots;
                for (var i = 0; i < slots.Length; i++)
                {
                    var stack = slots[i]?.Itemstack;
                    if (stack == null)
                        continue;

                    var temp = stack.Collectible.GetTemperature(Api.World, stack);
                    lowest = found ? Math.Min(lowest, temp) : temp;
                    found = true;
                }

                return found ? lowest : 20f;
            }

            return InputStack == null ? 20f : InputStack.Collectible.GetTemperature(Api.World, InputStack);
        }
        set
        {
            if (HasCharge())
            {
                var slots = inventory.CookingSlots;
                for (var i = 0; i < slots.Length; i++)
                {
                    var stack = slots[i]?.Itemstack;
                    stack?.Collectible.SetTemperature(Api.World, stack, value);
                }

                return;
            }

            if (InputStack != null)
                InputStack.Collectible.SetTemperature(Api.World, InputStack, value);
        }
    }

    public void HeatInput(float dt)
    {
        if (InputStack == null)
            return;

        var oldTemp = ChargeTemperature;
        var nowTemp = oldTemp;
        if (oldTemp < FurnaceTemperature)
        {
            var meltingPoint = InputStack.Collectible.GetMeltingPoint(Api.World, inventory, inventory[1]);
            var step = (1 + GameMath.Clamp((FurnaceTemperature - oldTemp) / 30f, 0f, 1.6f)) * dt * MeltSpeed;
            if (meltingPoint > 0 && nowTemp >= meltingPoint)
                step /= 11f;

            var newTemp = ChangeTemperature(oldTemp, FurnaceTemperature, step);
            var stackSize = Math.Max(1, InputStack.StackSize);
            newTemp = (newTemp + (stackSize - 1) * oldTemp) / stackSize;

            var maxTemp = 0;
            if (InputStack.ItemAttributes != null)
                maxTemp = Math.Max(InputStack.Collectible.CombustibleProps?.MaxTemperature ?? 0, InputStack.ItemAttributes["maxTemperature"]?.AsInt() ?? 0);
            else
                maxTemp = InputStack.Collectible.CombustibleProps?.MaxTemperature ?? 0;

            if (maxTemp > 0)
                newTemp = Math.Min(maxTemp, newTemp);

            if (oldTemp != newTemp)
            {
                ChargeTemperature = newTemp;
                nowTemp = newTemp;
            }
        }
        else if (oldTemp > FurnaceTemperature)
        {
            var cooled = ChangeTemperature(oldTemp, FurnaceTemperature, dt);
            if (cooled != oldTemp)
            {
                ChargeTemperature = cooled;
                nowTemp = cooled;
            }
        }

        // Расплавленный тигель только греем. DoSmelt вернул бы пустой тигель.
        if (InputStack.Collectible is BlockSmeltedContainer)
            return;

        var meltAt = InputStack.Collectible.GetMeltingPoint(Api.World, inventory, inventory[1]);
        if (meltAt > 0 && nowTemp >= meltAt)
        {
            var diff = nowTemp / meltAt;
            CookingTime += GameMath.Clamp((int)diff, 1, 30) * dt * MeltSpeed;
        }
        else if (CookingTime > 0)
        {
            CookingTime -= 1f;
        }
    }

    public void HeatOutput(float dt)
    {
        if (OutputStack == null)
            return;

        var oldTemp = OutputStack.Collectible.GetTemperature(Api.World, OutputStack);
        if (Math.Abs(oldTemp - FurnaceTemperature) < 1f)
            return;

        // Нагрев ускорен. Остывание идёт с обычной скоростью печи.
        var step = oldTemp > FurnaceTemperature ? dt : 2f * dt * MeltSpeed;
        var newTemp = ChangeTemperature(oldTemp, FurnaceTemperature, step);
        var maxTemp = Math.Max(OutputStack.Collectible.CombustibleProps?.MaxTemperature ?? 0, OutputStack.ItemAttributes?["maxTemperature"]?.AsInt() ?? 0);
        if (maxTemp > 0)
            newTemp = Math.Min(maxTemp, newTemp);

        if (oldTemp != newTemp)
            OutputStack.Collectible.SetTemperature(Api.World, OutputStack, newTemp);
    }

    float MaxCookingTime()
    {
        if (InputStack == null)
            return 30f;

        return Math.Max(1f, InputStack.Collectible.GetMeltingDuration(Api.World, inventory, inventory[1]));
    }

    void CastIronInsteadOfBloom()
    {
        var changed = ReplaceBloom(inventory[1].Itemstack);
        changed |= ReplaceBloom(inventory[2].Itemstack);
        if (changed)
            MarkDirty(true);
    }

    bool ReplaceBloom(ItemStack? stack)
    {
        if (stack?.Collectible is not BlockSmeltedContainer container)
            return false;

        var contents = container.GetContents(Api.World, stack);
        if (contents.Key?.Collectible?.Code?.Path != "ironbloom")
            return false;

        var ingot = Api.World.GetItem(new AssetLocation("game:ingot-iron"));
        if (ingot == null)
            return false;

        var temp = stack.Collectible.GetTemperature(Api.World, stack);
        container.SetContents(stack, new ItemStack(ingot), contents.Value);
        stack.Collectible.SetTemperature(Api.World, stack, temp);
        return true;
    }

    public void SmeltItems()
    {
        if (InputStack?.Collectible is not BlockSmeltingContainer)
            return;

        var inputTemp = ChargeTemperature;
        InputStack.Collectible.DoSmelt(Api.World, inventory, inventory[1], inventory[2]);
        CookingTime = 0;

        var left = inventory[1].Itemstack;
        if (left != null)
            left.Collectible.SetTemperature(Api.World, left, inputTemp);

        var right = inventory[2].Itemstack;
        if (right != null)
            right.Collectible.SetTemperature(Api.World, right, inputTemp);

        MarkDirty(true);
    }

    public static float ChangeTemperature(float fromTemp, float toTemp, float dt)
    {
        var diff = Math.Abs(fromTemp - toTemp);
        dt += dt * (diff / 28f);
        if (diff < dt)
            return toTemp;

        if (fromTemp > toTemp)
            dt = -dt;

        if (Math.Abs(fromTemp - toTemp) < 1f)
            return toTemp;

        return fromTemp + dt;
    }

    public void OnBlockInteract(IPlayer byPlayer)
    {
        if (Api.Side == EnumAppSide.Client)
            return;

        byte[] data;
        using (var ms = new MemoryStream())
        {
            var writer = new BinaryWriter(ms);
            writer.Write(DialogTitle);
            var tree = new TreeAttribute();
            inventory.ToTreeAttributes(tree);
            tree.ToBytes(writer);
            data = ms.ToArray();
        }

        ((ICoreServerAPI)Api).Network.SendBlockEntityPacket((IServerPlayer)byPlayer, Pos, (int)EnumIndFurnacePacket.OpenGui, data);
        byPlayer.InventoryManager.OpenInventory(inventory);
    }

    void SetDialogValues(ITreeAttribute dialogTree)
    {
        dialogTree.SetFloat("furnaceTemperature", FurnaceTemperature);
        dialogTree.SetFloat("oreCookingTime", CookingTime);

        if (InputStack != null)
        {
            dialogTree.SetFloat("chargeTemperature", ChargeTemperature);
            dialogTree.SetFloat("maxOreCookingTime", MaxCookingTime());
        }
        else
        {
            dialogTree.RemoveAttribute("chargeTemperature");
            dialogTree.RemoveAttribute("maxOreCookingTime");
        }

        var outputText = InputStack?.Collectible is BlockSmeltingContainer ? inventory.GetOutputText() : "";
        dialogTree.SetString("outputText", outputText ?? "");
        dialogTree.SetInt("haveCookingContainer", inventory.HaveCookingContainer ? 1 : 0);
        dialogTree.SetInt("quantityCookingSlots", inventory.CookingSlots?.Length ?? 0);
    }

    public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor worldForResolving)
    {
        base.FromTreeAttributes(tree, worldForResolving);
        Inventory.FromTreeAttributes(tree.GetTreeAttribute("inventory"));
        FurnaceTemperature = tree.GetFloat("furnaceTemperature", 20f);
        CookingTime = tree.GetFloat("oreCookingTime");

        if (Api?.Side == EnumAppSide.Client && _clientDialog != null)
            SetDialogValues(_clientDialog.Attributes);
    }

    public override void ToTreeAttributes(ITreeAttribute tree)
    {
        base.ToTreeAttributes(tree);
        var invtree = new TreeAttribute();
        Inventory.ToTreeAttributes(invtree);
        tree["inventory"] = invtree;
        tree.SetFloat("furnaceTemperature", FurnaceTemperature);
        tree.SetFloat("oreCookingTime", CookingTime);
    }

    public override void OnBlockPlaced(ItemStack? byItemStack = null)
    {
        base.OnBlockPlaced(byItemStack);
        if (ElectricalProgressive == null || byItemStack == null)
            return;

        LoadEProperties.Load(Block, this);
    }

    public override void OnBlockBroken(IPlayer? byPlayer = null)
    {
        if (Api.World is IServerWorldAccessor)
            Inventory.DropAll(Pos.ToVec3d().Add(0.5, 0.5, 0.5));

        base.OnBlockBroken(byPlayer);
    }

    public override void OnBlockRemoved()
    {
        base.OnBlockRemoved();
        DisposeCrucibleRenderer();
    }

    public override void OnBlockUnloaded()
    {
        base.OnBlockUnloaded();
        ElectricalProgressive?.OnBlockUnloaded();
        UnregisterGameTickListener(_tickId);
        UnregisterGameTickListener(_syncId);
        DisposeCrucibleRenderer();
        _clientDialog?.TryClose();
        _clientDialog?.Dispose();
        _clientDialog = null;
        _mesh?.Dispose();
        _mesh = null;
        _resultingShape = null;
    }

    void DisposeCrucibleRenderer()
    {
        _crucibleRenderer?.Dispose();
        _crucibleRenderer = null;
    }

    public override void OnReceivedClientPacket(IPlayer player, int packetid, byte[] data)
    {
        // База рассылает пакет всем behavior'ам — без этого вызова BEBehaviorElectricalProgressive
        // не получает MyPacketIdForServer и тултип печи показывает нули.
        base.OnReceivedClientPacket(player, packetid, data);

        if (packetid < 1000)
        {
            Inventory.InvNetworkUtil.HandleClientPacket(player, packetid, data);
            Api.World.BlockAccessor.GetChunkAtBlockPos(Pos).MarkModified();
            return;
        }

        if (packetid == (int)EnumIndFurnacePacket.CloseGui || packetid == (int)EnumBlockEntityPacketId.Close)
            player.InventoryManager?.CloseInventory(Inventory);
    }

    public override void OnReceivedServerPacket(int packetid, byte[] data)
    {
        // База рассылает пакет всем behavior'ам — иначе BEBehaviorElectricalProgressive
        // не получит ответ MyPacketIdForClient с информацией о сети.
        base.OnReceivedServerPacket(packetid, data);

        if (packetid != (int)EnumIndFurnacePacket.OpenGui || Api is not ICoreClientAPI capi)
            return;

        using var ms = new MemoryStream(data);
        var reader = new BinaryReader(ms);
        var dialogTitle = reader.ReadString();
        var tree = new TreeAttribute();
        tree.FromBytes(reader);
        Inventory.FromTreeAttributes(tree);
        Inventory.ResolveBlocksOrItems();

        if (_clientDialog != null)
        {
            // TryClose вызывает OnClosed, тот уже обнуляет диалог.
            _clientDialog.TryClose();
            _clientDialog?.Dispose();
            _clientDialog = null;
            return;
        }

        var dtree = new SyncedTreeAttribute();
        SetDialogValues(dtree);
        _clientDialog = new GuiDialogEInductionFurnace(dialogTitle, Inventory, Pos, dtree, capi);
        _clientDialog.OnClosed += () =>
        {
            _clientDialog?.Dispose();
            _clientDialog = null;
        };
        _clientDialog.TryOpen();
    }

    public override void OnStoreCollectibleMappings(Dictionary<int, AssetLocation> blockIdMapping, Dictionary<int, AssetLocation> itemIdMapping)
    {
        StoreSlots(Inventory, blockIdMapping, itemIdMapping);
        if (inventory.CookingSlots != null)
            StoreSlots(inventory.CookingSlots, blockIdMapping, itemIdMapping);
    }

    public override void OnLoadCollectibleMappings(IWorldAccessor worldForResolve, Dictionary<int, AssetLocation> oldBlockIdMapping, Dictionary<int, AssetLocation> oldItemIdMapping, int schematicSeed, bool resolveImports)
    {
        LoadSlots(Inventory, worldForResolve, oldBlockIdMapping, oldItemIdMapping);
        if (inventory.CookingSlots != null)
            LoadSlots(inventory.CookingSlots, worldForResolve, oldBlockIdMapping, oldItemIdMapping);
    }

    void StoreSlots(IEnumerable<ItemSlot> slots, Dictionary<int, AssetLocation> blockIdMapping, Dictionary<int, AssetLocation> itemIdMapping)
    {
        foreach (var slot in slots)
        {
            if (slot?.Itemstack == null)
                continue;

            if (slot.Itemstack.Class == EnumItemClass.Item)
                itemIdMapping[slot.Itemstack.Item.Id] = slot.Itemstack.Item.Code;
            else
                blockIdMapping[slot.Itemstack.Block.BlockId] = slot.Itemstack.Block.Code;

            slot.Itemstack.Collectible.OnStoreCollectibleMappings(Api.World, slot, blockIdMapping, itemIdMapping);
        }
    }

    void LoadSlots(IEnumerable<ItemSlot> slots, IWorldAccessor worldForResolve, Dictionary<int, AssetLocation> oldBlockIdMapping, Dictionary<int, AssetLocation> oldItemIdMapping)
    {
        foreach (var slot in slots)
        {
            if (slot?.Itemstack == null)
                continue;

            if (!slot.Itemstack.FixMapping(oldBlockIdMapping, oldItemIdMapping, worldForResolve))
                slot.Itemstack = null;
            else
                slot.Itemstack.Collectible.OnLoadCollectibleMappings(worldForResolve, slot, oldBlockIdMapping, oldItemIdMapping, false);
        }
    }

    internal int FacingRotation()
    {
        return Block.Variant["side"] switch
        {
            "east" => 270,
            "south" => 180,
            "west" => 90,
            _ => 0
        };
    }

    void InitAnimator()
    {
        var anim = Anim;
        if (anim == null || Block?.Shape?.Base == null)
            return;

        var shapePath = Block.Shape.Base.Clone().WithPathPrefixOnce("shapes/").WithPathAppendixOnce(".json");
        var shape = Shape.TryGet(Api, shapePath);
        if (shape == null)
            return;

        _mesh = anim.CreateMesh(InventoryClassName + "-" + Pos, shape, out _resultingShape, null);
        anim.InitializeAnimator(InventoryClassName + "-" + Pos, _mesh, _resultingShape, new Vec3f(0, FacingRotation(), 0f));
    }

    void UpdateWorkingAnim()
    {
        var anim = Anim;
        if (anim == null)
            return;

        var should = Block.Variant["state"] == "enabled";
        var playing = anim.activeAnimationsByAnimCode?.ContainsKey("work-on") == true;
        if (should == playing && should == _animOn)
            return;

        if (should && !playing)
        {
            anim.StartAnimation(new AnimationMetaData
            {
                Animation = "work-on",
                Code = "work-on",
                AnimationSpeed = 1f
            });
        }
        else if (!should && playing)
        {
            anim.StopAnimation("work-on");
        }

        if (should != _animOn)
            MarkDirty(true);

        _animOn = should;
    }

    public override bool OnTesselation(ITerrainMeshPool mesher, ITesselatorAPI tessThreadTesselator)
    {
        var construct = GetBehavior<BEBehaviorMachineConstruct>();
        if (construct is { IsRenderingBlueprint: true })
            return base.OnTesselation(mesher, tessThreadTesselator);

        return Anim?.activeAnimationsByAnimCode?.ContainsKey("work-on") == true;
    }

    internal ItemStack? VisibleCrucible()
    {
        if (InputStack?.Collectible is BlockSmeltingContainer or BlockSmeltedContainer)
            return InputStack;

        if (OutputStack?.Collectible is BlockSmeltingContainer or BlockSmeltedContainer)
            return OutputStack;

        return null;
    }

    void UpdateCrucibleRenderer()
    {
        if (_crucibleRenderer == null || Api?.World == null)
            return;

        var stack = VisibleCrucible();
        if (stack == null)
        {
            _crucibleRenderer.Clear();
            return;
        }

        var shown = _crucibleRenderer.ContentStack;
        if (shown != null && shown.Equals(Api.World, stack, GlobalConstants.IgnoredStackAttributes))
            return;

        _crucibleRenderer.SetContents(stack);
    }
}
