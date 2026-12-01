using ElectricalProgressive.Content.Block;
using ElectricalProgressive.Utils;
using System;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using MachineConstruct = global::ElectricalProgressive.Construction.BEBehaviorMachineConstruct;

namespace ElectricalProgressive.Content.EAquaAccum;

public class BlockEntityEAquaAccum : BlockEntityGenericTypedContainer
{
    // === ИНТЕРФЕЙСЫ И СООБЩЕНИЯ ===

    private InventoryEAquaAccum _inventory;
    private GuiDialogEAquaAccum _clientDialog;

    // === СВОЙСТВА ===

    public override InventoryBase Inventory => _inventory;
    public override string DialogTitle => Lang.Get("eaquaaccum-title-gui");
    public override string InventoryClassName => "ewaterpump";

    /// <summary>
    /// Машина готова к работе (сборка Core MachineConstruct завершена / formed).
    /// </summary>
    public bool StructureComplete
    {
        get
        {
            var construct = GetBehavior<MachineConstruct>();
            if (construct != null && construct.HasConstruction)
                return construct.IsReady;
            return true;
        }
    }

    public bool IsFormed => Block?.Variant?["state"] == "formed";


    // === НАСТРОЙКИ КОНДЕНСАЦИИ ===
    private int _maxConsumption = 80;
    private ICoreClientAPI _capi;
    private bool _wasCondensingLastTick;
    private float _powerDisplay;
    public float PumpProgress { get; private set; }

    // НАКОПЛЕНИЕ ДРОБНОЙ ЧАСТИ ВОДЫ
    private float _pendingWaterFraction = 0f;

    // Текущая сила осадков (дождь и снег), 0 в ясную погоду.
    private float _currentRainfall;
    private long _lastClimateCheck;
    private const int CLIMATE_CHECK_INTERVAL_MS = 2000;
    private WeatherSystemBase? _weather;
    private readonly Vec3d _weatherPos = new();

    // === КОНСТАНТЫ КОНДЕНСАЦИИ ===
    private const float BASE_EFFICIENCY = 0.00333f; // литров на 1 Дж (150 Вт * 1с = 0.5 л)

    // === ЗВУК ===
    private ILoadedSound _pumpSound;
    private AssetLocation _pumpSoundLocation = new AssetLocation("electricalprogressiveindustry:sounds/eaquaaccum/condenser.ogg");

    // === АНИМАЦИЯ ===
    private BlockEntityAnimationUtil AnimUtil => GetBehavior<BEBehaviorAnimatable>()?.animUtil;
    private static MeshData? _mesh;
    private static Shape? _resultingShape;
    private bool _animatorReadyForFormed;
    public BEBehaviorElectricalProgressive ElectricalProgressive => GetBehavior<BEBehaviorElectricalProgressive>();
    public BEBehaviorEAquaAccum PowerBehavior => GetBehavior<BEBehaviorEAquaAccum>();

    // === НАПРАВЛЕНИЕ ===
    public Facing Facing
    {
        get => this._facing;
        set
        {
            if (value != this._facing)
            {
                this.ElectricalProgressive!.Connection = FacingHelper.FullFace(this._facing = value);
            }
        }
    }
    private Facing _facing = Facing.None;

    // === СВОЙСТВА ЖИДКОСТИ ===
    public float LiquidAmount
    {
        get
        {
            if (_inventory.LiquidSlot.Empty) return 0f;

            var props = BlockLiquidContainerBase.GetContainableProps(_inventory.LiquidSlot.Itemstack);
            if (props == null) return 0f;

            return (float)_inventory.LiquidSlot.Itemstack.StackSize / props.ItemsPerLitre;
        }
    }

    public float LiquidCapacity => 100f;
    public ItemSlot LiquidSlot => _inventory.LiquidSlot;

    public ItemStack LiquidStack
    {
        get => _inventory.LiquidSlot.Itemstack;
        set
        {
            _inventory.LiquidSlot.Itemstack = value;
            _inventory.LiquidSlot.MarkDirty();
        }
    }

    // === СТАТУС КОНДЕНСАЦИИ ===
    public enum CondensationStatus
    {
        NoPower,
        TankFull,
        Condensing
    }

    public BlockEntityEAquaAccum()
    {
        this._inventory = new InventoryEAquaAccum();
        this._inventory.SlotModified += OnSlotModified;
    }

    public override void Initialize(ICoreAPI api)
    {
        base.Initialize(api);
        // В конструкторе Block ещё пустой, GetAttributeInt отдавал запасные 150.
        // Шкала тогда доходила только до серой половины при реальных 80 Вт.
        _maxConsumption = MyMiniLib.GetAttributeInt(Block, "maxConsumption", 80);

        this._inventory.LateInitialize("ewaterpump-" + Pos, api);
        (_inventory as InventoryEAquaAccum)?.SetBlockPos(Pos);
        
        // ПРИНУДИТЕЛЬНО обновляем ёмкость слота после инициализации
        (_inventory as InventoryEAquaAccum)?.UpdateLiquidSlotCapacity();

        this.RegisterGameTickListener(UpdateCondenser, 50);
        UpdateClimateData();

        if (api.Side == EnumAppSide.Client)
        {
            _capi = api as ICoreClientAPI;
            EnsureAnimatorReady();
        }
    }

    private void EnsureAnimatorReady()
    {
        if (Api?.Side != EnumAppSide.Client || AnimUtil == null)
            return;

        if (!IsFormed)
            return;

        if (_animatorReadyForFormed && AnimUtil.animator != null)
            return;

        PrepareAnimUtil(Api, InventoryClassName);
        AnimUtil.InitializeAnimator(
            InventoryClassName,
            _mesh,
            _resultingShape,
            new Vec3f(0, GetRotation(), 0f));
        _animatorReadyForFormed = true;
    }

    private Vintagestory.API.Common.Block? GetFormedBlockForAnim(ICoreAPI api)
    {
        if (Block?.Variant == null || !Block.Variant.ContainsKey("state"))
            return Block;

        return api.World.GetBlock(Block.CodeWithVariant("state", "formed")) ?? Block;
    }

    private void PrepareAnimUtil(ICoreAPI api, string cacheDictKey)
    {
        if (AnimUtil == null)
            return;

        var shapeBlock = GetFormedBlockForAnim(api) ?? Block;
        if (shapeBlock?.Shape?.Base == null)
            return;

        AssetLocation shapePath = shapeBlock.Shape.Base.Clone()
            .WithPathPrefixOnce("shapes/")
            .WithPathAppendixOnce(".json");

        Shape shape = Shape.TryGet(api, shapePath);
        if (shape == null)
            return;

        _mesh = AnimUtil.CreateMesh(cacheDictKey + "-formed", shape, out _resultingShape, null);
    }

    public int GetRotation()
    {
        var side = Block.Variant["side"];
        var adjustedIndex = ((BlockFacing.FromCode(side)?.HorizontalAngleIndex ?? 1) + 3) & 3;
        return adjustedIndex * 90;
    }

    private void OnSlotModified(int slotid)
    {
        MarkDirty();
        if (Api is ICoreClientAPI)
        {
            UpdateGui();
        }
    }

    public void UpdateGui()
    {
        if (Api != null && Api.Side == EnumAppSide.Client && _clientDialog != null && _clientDialog.IsOpened())
        {
            _clientDialog.Update(PumpProgress, LiquidAmount, LiquidCapacity, GetCondensationStatus());
        }
    }

    public CondensationStatus GetCondensationStatus()
    {
        if (PowerBehavior == null || ElectricalProgressive == null)
            return CondensationStatus.NoPower;

        if (IsFull())
            return CondensationStatus.TankFull;

        // Проверяем есть ли потребление энергии
        if (PowerBehavior.PowerSetting > 0)
            return CondensationStatus.Condensing;

        return CondensationStatus.NoPower;
    }

    private void UpdateClimateData()
    {
        if (Api?.World == null) return;

        long now = Api.World.ElapsedMilliseconds;
        if (now - _lastClimateCheck < CLIMATE_CHECK_INTERVAL_MS) return;
        _lastClimateCheck = now;

        try
        {
            _weather ??= Api.ModLoader.GetModSystem<WeatherSystemBase>();
            if (_weather == null)
                return;

            // Сила погоды в этой точке: дождь и снег приходят одним числом.
            _weatherPos.Set(Pos.X + 0.5, Pos.Y + 0.5, Pos.Z + 0.5);
            var precip = (float)_weather.GetPrecipitation(_weatherPos);
            _currentRainfall = GameMath.Clamp(precip, 0f, 1f);
        }
        catch
        {
            // Система погоды ещё не готова — оставляем прошлое значение.
        }
    }

    private float TickShare()
    {
        int speed = Math.Max(1, global::ElectricalProgressive.ElectricalProgressive.speedOfElectricity);
        return Math.Min(1f, 0.1f * speed);
    }

    private float GetCurrentRainfallFactor()
    {
        // Ясная погода на полном потреблении даёт 0.1 л/с. В бурю множитель 1.
        const float minClearLitres = 0.1f;
        float fullStorm = BASE_EFFICIENCY * _maxConsumption * TickShare();
        float clear = fullStorm > 0.0001f
            ? GameMath.Clamp(minClearLitres / fullStorm, 0f, 1f)
            : 1f;
        return clear + _currentRainfall * (1f - clear);
    }

    public float CurrentPrecipitation => _currentRainfall;

    public int MaxConsumption => _maxConsumption;

    /// <summary>
    /// Литры в секунду с учётом погоды, отдачи и потолка тика сети.
    /// </summary>
    public float GetCurrentCondensationRate()
    {
        var watts = PowerBehavior?.PowerSetting ?? 0;
        if (watts <= 0 || _maxConsumption <= 0)
            return 0f;

        float nominal = BASE_EFFICIENCY * GetCurrentRainfallFactor() * GetCurrentEfficiencyFactor() * watts;
        return nominal * TickShare();
    }

    public static string PrecipitationLangKey(float precip)
    {
        if (precip < 0.05f) return "electricalprogressiveindustry:eaquaaccum-weather-clear";
        if (precip < 0.3f) return "electricalprogressiveindustry:eaquaaccum-weather-light";
        if (precip < 0.6f) return "electricalprogressiveindustry:eaquaaccum-weather-moderate";
        if (precip < 0.85f) return "electricalprogressiveindustry:eaquaaccum-weather-heavy";
        return "electricalprogressiveindustry:eaquaaccum-weather-storm";
    }

    private float GetCurrentEfficiencyFactor()
    {
        float powerRatio = Math.Min(PowerBehavior.PowerSetting / (float)_maxConsumption, 1f);
        return 0.2f + (powerRatio * 0.8f);
    }

    /// <summary>
    /// Добавить энергию для производства воды
    /// </summary>
    public void AddEnergy(float energyAmount)
    {
        if (!StructureComplete) return;
        if (energyAmount <= 0) return;
        if (IsFull()) return;
    
        // Эффективность преобразования энергии в воду (литров на 1 Дж)
        // При 150 Вт за 1 секунду = 150 Дж -> должно давать ~0.5 литра воды
        // Значит 1 литр = 300 Дж, или 0.00333 литра на 1 Дж
        const float BASE_EFFICIENCY = 0.00333f;
    
        float rainfallFactor = GetCurrentRainfallFactor();
        float powerRatio = Math.Min(PowerBehavior.PowerSetting / (float)_maxConsumption, 1f);
        float efficiencyFactor = 0.2f + (powerRatio * 0.8f);
    
        float totalEfficiency = BASE_EFFICIENCY * rainfallFactor * efficiencyFactor;
        float waterToProduce = energyAmount * totalEfficiency;
    
        if (waterToProduce <= 0.0001f) return;
    
        // Добавляем к дробной части воды
        _pendingWaterFraction += waterToProduce;
    
        // Если накопилось достаточно для добавления хотя бы 1 мл
        if (_pendingWaterFraction >= 0.001f)
        {
            float waterToAdd = _pendingWaterFraction;
            float availableSpace = LiquidCapacity - LiquidAmount;
            waterToAdd = Math.Min(waterToAdd, availableSpace);
        
            if (waterToAdd > 0.001f)
            {
                AddWater(waterToAdd);
                _pendingWaterFraction -= waterToAdd;
                PumpProgress = LiquidAmount / LiquidCapacity;
            
                // Лог для отладки
                if (Api.Side == EnumAppSide.Server)
                {
                    Api.Logger.Notification($"[AquaAccum] Produced {waterToAdd:F4} L water, total: {LiquidAmount:F2}/{LiquidCapacity} L");
                }
            }
        }
    
        UpdateState();
    }

    private void AddWater(float litres)
    {
        if (litres <= 0) return;

        var waterStack = CreateWaterStack(litres);
        if (waterStack == null) return;

        if (LiquidSlot.Empty)
        {
            LiquidSlot.Itemstack = waterStack;
        }
        else if (LiquidSlot.Itemstack.Collectible.Code.Equals(waterStack.Collectible.Code))
        {
            var props = BlockLiquidContainerBase.GetContainableProps(waterStack);
            if (props == null) return;

            // ПРЕОБРАЗУЕМ ЛИТРЫ В ПРЕДМЕТЫ
            float itemsToAddFloat = litres * props.ItemsPerLitre;
            int itemsToAdd = (int)Math.Round(itemsToAddFloat, MidpointRounding.AwayFromZero);
            itemsToAdd = Math.Max(1, itemsToAdd);
            
            int newSize = LiquidSlot.Itemstack.StackSize + itemsToAdd;
            
            // Проверяем максимальную ёмкость в литрах, а не MaxStackSize предмета!
            float maxItems = LiquidCapacity * props.ItemsPerLitre;
            if (newSize > maxItems)
            {
                newSize = (int)maxItems;
            }
            
            LiquidSlot.Itemstack.StackSize = newSize;
        }
        else
        {
            LiquidSlot.Itemstack = waterStack;
        }

        // Проверяем, не переполнен ли слот относительно ёмкости в литрах
        var checkProps = BlockLiquidContainerBase.GetContainableProps(LiquidSlot.Itemstack);
        if (checkProps != null)
        {
            float maxItems = LiquidCapacity * checkProps.ItemsPerLitre;
            if (LiquidSlot.Itemstack.StackSize > maxItems)
            {
                LiquidSlot.Itemstack.StackSize = (int)maxItems;
            }
        }

        LiquidSlot.MarkDirty();
    }

    private ItemStack CreateWaterStack(float litres)
    {
        var waterItem = Api.World.GetItem(new AssetLocation("game:bucket-water"));
        if (waterItem == null)
        {
            waterItem = Api.World.GetItem(new AssetLocation("waterportion"));
        }

        if (waterItem == null) return null;

        var waterStack = new ItemStack(waterItem);
        var props = BlockLiquidContainerBase.GetContainableProps(waterStack);
        if (props == null) return null;

        // Рассчитываем размер стака, но не больше максимальной ёмкости
        int stackSize = (int)Math.Round(litres * props.ItemsPerLitre, MidpointRounding.AwayFromZero);
        float maxItems = LiquidCapacity * props.ItemsPerLitre;
        stackSize = (int)Math.Min(stackSize, maxItems);
        waterStack.StackSize = Math.Max(1, stackSize);
        return waterStack;
    }

    public int TryPutLiquidFromStack(ItemStack liquidStack, float desiredLitres)
    {
        if (liquidStack == null) return 0;

        var props = BlockLiquidContainerBase.GetContainableProps(liquidStack);
        if (props != null && props.Containable)
        {
            float itemsPerLitre = props.ItemsPerLitre;
            int desiredItems = (int)(itemsPerLitre * desiredLitres);
            float availItems = liquidStack.StackSize;
            float maxItems = LiquidCapacity * itemsPerLitre;

            ItemStack currentStack = LiquidStack;

            if (currentStack == null)
            {
                int placeableItems = (int)GameMath.Min(desiredItems, maxItems, availItems);
                int movedItems = Math.Min(desiredItems, placeableItems);

                if (movedItems > 0)
                {
                    ItemStack placedstack = liquidStack.Clone();
                    placedstack.StackSize = movedItems;
                    LiquidStack = placedstack;

                    MarkDirty();
                    UpdateState();

                    return movedItems;
                }
            }
            else
            {
                if (!currentStack.Equals(Api.World, liquidStack, GlobalConstants.IgnoredStackAttributes))
                    return 0;

                int placeableItems = (int)Math.Min(availItems, maxItems - (float)currentStack.StackSize);
                int movedItems = Math.Min(placeableItems, desiredItems);

                if (movedItems > 0)
                {
                    currentStack.StackSize += movedItems;
                    LiquidSlot.MarkDirty();
                    MarkDirty();
                    UpdateState();

                    return movedItems;
                }
            }
        }

        return 0;
    }

    public bool IsFull()
    {
        return LiquidAmount >= LiquidCapacity - 0.01f;
    }

    private void StartAnimation()
    {
        if (Api?.Side != EnumAppSide.Client)
            return;

        EnsureAnimatorReady();
        if (AnimUtil == null)
            return;

        if (AnimUtil.activeAnimationsByAnimCode.ContainsKey("work-on") == false)
        {
            AnimUtil.StartAnimation(new AnimationMetaData()
            {
                Animation = "work-on",
                Code = "work-on",
                AnimationSpeed = 1f,
                EaseOutSpeed = 4f,
                EaseInSpeed = 1f
            });
        }
    }

    private void StopAnimation()
    {
        if (Api?.Side != EnumAppSide.Client || AnimUtil == null)
            return;

        if (AnimUtil.activeAnimationsByAnimCode.ContainsKey("work-on") == true)
        {
            AnimUtil.StopAnimation("work-on");
        }
    }

    private void StartSound()
    {
        if (_pumpSound != null || Api?.Side != EnumAppSide.Client)
            return;

        _pumpSound = _capi.World.LoadSound(new SoundParams()
        {
            Location = _pumpSoundLocation,
            ShouldLoop = true,
            Position = this.Pos.ToVec3f().Add(0.5f, 0.25f, 0.5f),
            DisposeOnFinish = false,
            Volume = 0.6f,
            Range = 16f
        });

        _pumpSound?.Start();
    }

    private void StopSound()
    {
        if (_pumpSound == null)
            return;

        _pumpSound.Stop();
        _pumpSound?.Dispose();
        _pumpSound = null;
    }

    private void UpdateState()
    {
        if (Api != null && Api.Side == EnumAppSide.Client && _clientDialog != null && _clientDialog.IsOpened())
        {
            _clientDialog.Update(PumpProgress, LiquidAmount, LiquidCapacity, GetCondensationStatus());
        }
        MarkDirty();
    }

    private void UpdateCondenser(float dt)
    {
        if (PowerBehavior == null || ElectricalProgressive == null || !StructureComplete)
        {
            StopAnimation();
            StopSound();
            return;
        }

        UpdateClimateData();

        // Просто обновляем статус для GUI
        var status = GetCondensationStatus();
        var isCondensingNow = status == CondensationStatus.Condensing;

        if (isCondensingNow)
        {
            if (!_wasCondensingLastTick)
            {
                StartSound();
                StartAnimation();
            }
        
            // Обновляем GUI
            UpdateState();
        
            // Лог для отладки
            if (Api.Side == EnumAppSide.Server && Api.World.ElapsedMilliseconds % 5000 < 50)
            {
                Api.Logger.Notification($"[AquaAccum] Status: Condensing, Power: {PowerBehavior.PowerSetting}/{_maxConsumption} W, Water: {LiquidAmount:F2}/{LiquidCapacity} L");
            }
        }
        else if (_wasCondensingLastTick)
        {
            StopAnimation();
            StopSound();
            MarkDirty(true);
        
            if (Api.Side == EnumAppSide.Server)
            {
                Api.Logger.Notification($"[AquaAccum] Stopped: {status}");
            }
        }

        _wasCondensingLastTick = isCondensingNow;

        if (Api.Side == EnumAppSide.Client)
            UpdatePowerIndicator(dt);
    }

    /// <summary>
    /// Ползунок Cube240 на правой шкале бочки. 0 Вт — низ, maxConsumption — верх.
    /// </summary>
    private void UpdatePowerIndicator(float dt)
    {
        if (!IsFormed)
            return;

        EnsureAnimatorReady();
        if (AnimUtil?.animator == null)
            return;

        if (!AnimUtil.activeAnimationsByAnimCode.ContainsKey("power"))
        {
            AnimUtil.StartAnimation(new AnimationMetaData
            {
                Animation = "power",
                Code = "power",
                AnimationSpeed = 0.0001f,
                EaseInSpeed = 1000f,
                EaseOutSpeed = 1000f,
                Weight = 1f,
                BlendMode = EnumAnimationBlendMode.Add
            });
            // Иначе чанк оставляет статичный Cube240 в середине шкалы.
            MarkDirty(true);
        }

        var watts = PowerBehavior?.PowerSetting ?? 0;
        var ratio = _maxConsumption > 0
            ? GameMath.Clamp(watts / (float)_maxConsumption, 0f, 1f)
            : 0f;

        var k = GameMath.Clamp(dt * 8f, 0.05f, 1f);
        _powerDisplay += (ratio - _powerDisplay) * k;
        SetAnimFrame("power", _powerDisplay);
    }

    private void SetAnimFrame(string code, float t)
    {
        var anims = AnimUtil?.animator?.Animations;
        if (anims == null)
            return;

        foreach (var anim in anims)
        {
            var animCode = anim?.Animation?.Code ?? anim?.Animation?.Name;
            if (!string.Equals(animCode, code, StringComparison.OrdinalIgnoreCase))
                continue;

            var frames = anim.Animation.QuantityFrames;
            anim.CurrentFrame = t >= 0.999f
                ? Math.Max(frames - 1, 1)
                : GameMath.Clamp(t, 0f, 1f) * Math.Max(frames - 1, 1);
            break;
        }
    }

    public override bool OnPlayerRightClick(IPlayer byPlayer, BlockSelection blockSel)
    {
        if (!StructureComplete)
            return true;

        if (Api.Side == EnumAppSide.Client)
        {
            toggleInventoryDialogClient(byPlayer, () =>
            {
                _clientDialog = new GuiDialogEAquaAccum(DialogTitle, Inventory, Pos, _capi, this);
                _clientDialog.Update(PumpProgress, LiquidAmount, LiquidCapacity, GetCondensationStatus());
                return _clientDialog;
            });
        }
        return true;
    }

    public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor worldForResolving)
    {
        base.FromTreeAttributes(tree, worldForResolving);

        if (tree.HasAttribute("inventory"))
        {
            this._inventory.FromTreeAttributes(tree.GetTreeAttribute("inventory"));
        }

        this.PumpProgress = tree.GetFloat("pumpProgress", 0);
        this._pendingWaterFraction = tree.GetFloat("pendingWaterFraction", 0);

        if (this.Api != null)
        {
            this._inventory.AfterBlocksLoaded(this.Api.World);
            // КРИТИЧЕСКИ ВАЖНО: обновляем ёмкость слота после загрузки
            (_inventory as InventoryEAquaAccum)?.UpdateLiquidSlotCapacity();
        }

        if (Api is ICoreClientAPI)
            EnsureAnimatorReady();
    }

    public override void ToTreeAttributes(ITreeAttribute tree)
    {
        base.ToTreeAttributes(tree);

        var invTree = new TreeAttribute();
        this._inventory.ToTreeAttributes(invTree);
        tree["inventory"] = invTree;

        tree.SetFloat("pumpProgress", this.PumpProgress);
        tree.SetFloat("pendingWaterFraction", this._pendingWaterFraction);
        tree.SetBool("structureComplete", StructureComplete);
    }

    public override bool OnTesselation(ITerrainMeshPool mesher, ITesselatorAPI tesselator)
    {
        var construct = GetBehavior<MachineConstruct>();
        if (construct is { IsRenderingBlueprint: true })
            return base.OnTesselation(mesher, tesselator);

        if (IsFormed)
            EnsureAnimatorReady();

        base.OnTesselation(mesher, tesselator);

        // Аниматор рисует всю модель. Статичный меш держит Cube240 в позе сборки
        // (середина шкалы). Пока клип power жив, базовый меш не добавляем —
        // иначе при отключении тока рядом с падающей стрелкой появляется вторая.
        var anims = AnimUtil?.activeAnimationsByAnimCode;
        if (anims != null && (anims.ContainsKey("power") || anims.ContainsKey("work-on")))
            return true;

        return false;
    }

    public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc)
    {
        base.GetBlockInfo(forPlayer, dsc);

        if (!StructureComplete)
            return;

        var status = GetCondensationStatus();

        switch (status)
        {
            case CondensationStatus.Condensing:
                dsc.AppendLine(Lang.Get("electricalprogressiveindustry:eaquaaccum-status-condensing"));
                break;
            case CondensationStatus.NoPower:
                dsc.AppendLine(Lang.Get("electricalprogressiveindustry:eaquaaccum-status-nopower"));
                break;
            case CondensationStatus.TankFull:
                dsc.AppendLine(Lang.Get("electricalprogressiveindustry:eaquaaccum-status-full"));
                break;
        }

        dsc.AppendLine(Lang.Get("electricalprogressiveindustry:eaquaaccum-water",
            LiquidAmount.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture),
            LiquidCapacity.ToString("0", System.Globalization.CultureInfo.InvariantCulture)));

        if (PowerBehavior != null)
        {
            dsc.AppendLine(Lang.Get("electricalprogressiveindustry:eaquaaccum-power", PowerBehavior.PowerSetting, _maxConsumption));

            if (status == CondensationStatus.Condensing)
            {
                float currentRate = GetCurrentCondensationRate();
                dsc.AppendLine(Lang.Get("electricalprogressiveindustry:eaquaaccum-rate",
                    currentRate.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)));
                dsc.AppendLine(Lang.Get("electricalprogressiveindustry:eaquaaccum-weather",
                    Lang.Get(PrecipitationLangKey(_currentRainfall)),
                    (_currentRainfall * 100f).ToString("0", System.Globalization.CultureInfo.InvariantCulture)));

                if (currentRate > 0.0001f && LiquidAmount < LiquidCapacity)
                {
                    float timeToFill = (LiquidCapacity - LiquidAmount) / currentRate;
                    dsc.AppendLine(Lang.Get("electricalprogressiveindustry:eaquaaccum-fill",
                        timeToFill.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)));
                }
            }
        }
    }

    public override void OnBlockRemoved()
    {
        base.OnBlockRemoved();

        if (ElectricalProgressive != null)
        {
            ElectricalProgressive.Connection = Facing.None;
        }

        if (this.Api is ICoreClientAPI && this._clientDialog != null)
        {
            this._clientDialog?.TryClose();
            this._clientDialog = null;
        }

        StopAnimation();
        StopSound();

        if (this.Api.Side == EnumAppSide.Client && this.AnimUtil != null)
        {
            this.AnimUtil?.Dispose();
        }

        _mesh?.Dispose();
        _resultingShape = null;
    }

    public override void OnBlockUnloaded()
    {
        base.OnBlockUnloaded();
        this._clientDialog?.TryClose();
        StopSound();

        _mesh?.Dispose();
        _resultingShape = null;
        _capi = null!;
    }

    public override void OnReceivedClientPacket(IPlayer player, int packetid, byte[] data)
    {
        base.OnReceivedClientPacket(player, packetid, data);
        ElectricalProgressive?.OnReceivedClientPacket(player, packetid, data);
    }

    public override void OnReceivedServerPacket(int packetid, byte[] data)
    {
        base.OnReceivedServerPacket(packetid, data);
        ElectricalProgressive?.OnReceivedServerPacket(packetid, data);
    }
}