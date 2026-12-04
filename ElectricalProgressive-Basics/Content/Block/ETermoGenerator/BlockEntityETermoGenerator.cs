using ElectricalProgressive.Content.Block.Termoplastini;
using ElectricalProgressive.Utils;
using System;
using System.Collections.Generic;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;
using Vintagestory.GameContent;
using MachineConstruct = global::ElectricalProgressive.Construction.BEBehaviorMachineConstruct;

namespace ElectricalProgressive.Content.Block.ETermoGenerator;

public class BlockEntityETermoGenerator : BlockEntityGenericTypedContainer, IHeatSource
{

    private Facing _facing = Facing.None;
    private int _shownFuelSize = -1;

    public BEBehaviorElectricalProgressive? ElectricalProgressive => GetBehavior<BEBehaviorElectricalProgressive>();

    private static MeshData? _mesh; // кеш для меша, который используется в анимации. Кеш нужен, чтобы не загружать меш из ресурсов каждый раз при тесселяции блока, а использовать уже загруженный и обработанный меш.
    private static Shape? _resultingShape; // кеш для формы, которая используется в анимации. Кеш нужен, чтобы не загружать форму из ресурсов каждый раз при тесселяции блока, а использовать уже загруженную и обработанную форму.


    public Facing Facing
    {
        get => this._facing;
        set
        {
            if (value != this._facing)
            {
                this.ElectricalProgressive!.Connection =
                    FacingHelper.FullFace(this._facing = value);
            }
        }
    }


    private static readonly Dictionary<float, BlockFacing> varRotate = new()
    {
        { 180, BlockFacing.SOUTH },
        { 270, BlockFacing.EAST},
        { 0, BlockFacing.NORTH},
        { 90, BlockFacing.WEST}
    };


    ICoreClientAPI? _capi;
    ICoreServerAPI? _sapi;
    private InventoryTermoGenerator _inventory;
    private GuiBlockEntityETermoGenerator? _clientDialog;


    //private float prevGenTemp = 20f;
    public float _genTemp = 20f;

    /// <summary>
    /// Rэш для мэша топлива, где int - размер топлива в генераторе (от 0 до 8)
    /// </summary>
    private static readonly Dictionary<(int, float), MeshData> MeshData = new();


    /// <summary>
    /// Коэффициенты КПД в зависимости от высоты пластин
    /// </summary>
    public static readonly float[] KpdPerDistance =
    [
        0.15F, // 1-й 
        0.14F, // 2-й 
        0.13F, // 3-й 
        0.12F, // 4-й 
        0.11F, // 5-й 
        0.09F, // 6-й 
        0.08F, // 7-й 
        0.07F, // 8-й 
        0.06F, // 9-й 
        0.05F  // 10-й 
    ];

    /// <summary>
    /// Максимальная температура топлива
    /// </summary>
    private int _maxTemp;

    /// <summary>
    /// Текущее время горения топлива
    /// </summary>
    private float _fuelBurnTime;

    /// <summary>
    /// Максимальное время горения топлива
    /// </summary>
    private float _maxBurnTime;

    /// <summary>
    /// Температура в генераторе
    /// </summary>
    public float GenTemp => _genTemp;


    /// <summary>Сборка MachineConstruct завершена / formed.</summary>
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

    /// <summary>
    /// Собственно выходная максимальная мощность
    /// </summary>
    public float Power
    {
        get
        {
            if (!StructureComplete)
                return 0f;

            var envTemp = EnvironmentTemperature(); //температура окружающей среды
            if (Kpd > 0)
            {
                if (_genTemp <= envTemp) //окружающая среда теплее? 
                {
                    return 1f;
                }
                else
                {
                    return (_genTemp - envTemp) * Kpd / 2.0F;  //учитываем разницу температур с окружающей средой и КПД
                }
            }
            else
                return 1f;
        }
    }

    /// <summary>
    /// Подготавливает анимационный утилит: всегда полная модель termogenerator.
    /// Incomplete ходит по stage-shapes (base/base2/base3) — у них нет корректных
    /// open/close, а static-кэш _mesh иначе залипает на base после установки контроллера.
    /// </summary>
    private void PrepareAnimUtil(ICoreAPI api, string cacheDictKey)
    {
        if (_mesh != null && _resultingShape != null)
            return;

        // Полная formed-модель (анимации крышки / work-on)
        var shapePath = new AssetLocation(Block.Code.Domain,
            "shapes/block/termogenerator/termogenerator.json");
        var shape = Shape.TryGet(api, shapePath);

        // Fallback: текущий Block.Shape (если ассет переименован)
        if (shape == null && Block.Shape?.Base != null)
        {
            shapePath = Block.Shape.Base.Clone()
                .WithPathPrefixOnce("shapes/")
                .WithPathAppendixOnce(".json");
            shape = Shape.TryGet(api, shapePath);
        }

        if (shape == null)
            return;

        _mesh = AnimUtil.CreateMesh(cacheDictKey, shape, out _resultingShape, null);
    }

    /// <summary>
    /// КПД генератора в долях
    /// </summary>
    public float Kpd = 0f;

    /// <summary>
    /// Горизонтальные направления для смещения
    /// </summary>
    private static readonly BlockFacing[] OffsetsHorizontal = BlockFacing.HORIZONTALS;

    /// <summary>
    /// Слот для топлива в инвентаре генератора
    /// </summary>
    public ItemSlot FuelSlot => this._inventory[0];

    /// <summary>
    /// Сколько термопластин установлено в генераторе по высоте
    /// </summary>
    public int HeightTermoplastin = 0;



    /// <summary>
    /// Стак дял топлива в генераторе
    /// </summary>
    public ItemStack FuelStack
    {
        get { return this._inventory[0].Itemstack; }
        set
        {
            this._inventory[0].Itemstack = value;
            this._inventory[0].MarkDirty();
        }
    }

    /// <summary>
    /// Аниматор блока, используется для анимации открывания дверцы генератора
    /// </summary>
    private BlockEntityAnimationUtil AnimUtil
    {
        get { return GetBehavior<BEBehaviorAnimatable>()?.animUtil!; }
    }


    /// <summary>
    /// Запускает анимацию открытия дверцы
    /// </summary>
    public new void OpenLid()
    {
        if (AnimUtil?.activeAnimationsByAnimCode.ContainsKey("close") == true)
        {
            AnimUtil?.StopAnimation("close");
        }

        if (AnimUtil?.activeAnimationsByAnimCode.ContainsKey("open") == false)
        {
            AnimUtil?.StartAnimation(new AnimationMetaData()
            {
                Animation = "open",
                Code = "open",
                AnimationSpeed = 1.4f,
                EaseOutSpeed = 10,
                EaseInSpeed = 10
            });

            //применяем цвет и яркость
            Block.LightHsv = new byte[] { 7, 7, 11 };

       

            //добавляем звук
            _capi?.World.PlaySoundAt(new AssetLocation("game:sounds/block/cokeovendoor-open"), Pos.X, Pos.Y, Pos.Z, null, false, 8.0F, 0.4F);

        }

    }


    /// <summary>
    /// Закрывает дверцу генератора, останавливая анимацию открытия, если она запущена
    /// </summary>
    public new void CloseLid()
    {
        if (AnimUtil?.activeAnimationsByAnimCode.ContainsKey("open") == true)
        {
            AnimUtil?.StopAnimation("open");

            AnimUtil?.StartAnimation(new AnimationMetaData()
            {
                Animation = "close",
                Code = "close",
                AnimationSpeed = 1.4f,
                EaseOutSpeed = 10,
                EaseInSpeed = 10
            });

            //применяем цвет и яркость
            Block.LightHsv = new byte[] { 7, 7, 0 };

        

            //добавляем звук
            _capi?.World.PlaySoundAt(new AssetLocation("game:sounds/block/cokeovendoor-close"), Pos.X, Pos.Y, Pos.Z, null, false, 8.0F, 0.4F);
        }

    }


    /// <summary>
    /// Запускает анимацию работы
    /// </summary>
    public void StartWorkingAnim()
    {
        if (AnimUtil?.activeAnimationsByAnimCode.ContainsKey("work-on") == false && _genTemp>20)
        {
            AnimUtil?.StartAnimation(new AnimationMetaData()
            {
                Animation = "work-on",
                Code = "work-on",
                AnimationSpeed = 1f,
                EaseOutSpeed = 15,
                EaseInSpeed = 15
            });

            
        }

    }


    /// <summary>
    /// Останавливает анимацию работы
    /// </summary>
    public void StopWorkingAnim()
    {
        if (AnimUtil?.activeAnimationsByAnimCode.ContainsKey("work-on") == true)
        {
            AnimUtil?.StopAnimation("work-on");
          
        }
    }





    private long _listenerId;

    public override InventoryBase Inventory => _inventory;

    public override string DialogTitle => Lang.Get("electricalprogressivebasics:termogen");

    public override string InventoryClassName => "termogen";

    public BlockEntityETermoGenerator()
    {
        this._inventory = new InventoryTermoGenerator(null!, null!);
        this._inventory.SlotModified += OnSlotModified;
    }


    /// <summary>
    /// Инициализация блока
    /// </summary>
    /// <param name="api"></param>
    public override void Initialize(ICoreAPI api)
    {
        base.Initialize(api);

        if (api.Side == EnumAppSide.Server)
        {
            _sapi = api as ICoreServerAPI;
        }
        else
        {
            _capi = api as ICoreClientAPI;

            // инициализируем аниматор
            if (AnimUtil != null)
            {
                PrepareAnimUtil(api, InventoryClassName);
                AnimUtil.InitializeAnimator(InventoryClassName, _mesh, _resultingShape, new Vec3f(0, GetRotation(), 0f));
            }

        }

        this._inventory.Pos = this.Pos;
        this._inventory.LateInitialize(InventoryClassName + "-" + Pos, api);

        _listenerId=this.RegisterGameTickListener(new Action<float>(OnBurnTick), 1000);

        CanDoBurn();
    }


    /// <summary>
    /// Получает угол поворота блока в градусах
    /// </summary>
    /// <returns></returns>
    public int GetRotation()
    {
        var side = Block.Variant["side"];
        var adjustedIndex = ((BlockFacing.FromCode(side)?.HorizontalAngleIndex ?? 1) + 3) & 3;
        return adjustedIndex * 90;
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



    /// <summary>
    /// При ломании блока
    /// </summary>
    /// <param name="byPlayer"></param>
    public override void OnBlockBroken(IPlayer byPlayer = null!)
    {
        base.OnBlockBroken(null);
    }




    /// <summary>
    /// Отвечает за тепло отдаваемое в окружающую среду
    /// </summary>
    /// <param name="world"></param>
    /// <param name="heatSourcePos"></param>
    /// <param name="heatReceiverPos"></param>
    /// <returns></returns>
    public float GetHeatStrength(
      IWorldAccessor world,
      BlockPos heatSourcePos,
      BlockPos heatReceiverPos)
    {
        return Math.Max((float)(((float)this._genTemp - 20.0F) / ((float)1300F - 20.0F) * MyMiniLib.GetAttributeFloat(this.Block, "maxHeat", 0.0F)), 0.0f);
    }




    /// <summary>
    /// Получает температуру окружающей среды
    /// </summary>
    /// <returns></returns>
    protected virtual int EnvironmentTemperature()
    {
        return (int)this.Api.World.BlockAccessor.GetClimateAt(this.Pos, EnumGetClimateMode.ForSuppliedDate_TemperatureOnly, this.Api.World.Calendar.TotalDays).Temperature;
    }






    /// <summary>
    /// Вызывается при выгрузке блока
    /// </summary>
    public override void OnBlockUnloaded()
    {
        base.OnBlockUnloaded();

        MeshData?.Clear(); //не забываем очищать кэш мэша при выгрузке блока

        this.ElectricalProgressive?.OnBlockUnloaded(); // вызываем метод OnBlockUnloaded у BEBehaviorElectricalProgressive

        // закрываем диалоговое окно, если оно открыто
        if (this.Api is ICoreClientAPI && this._clientDialog != null)
        {
            this._clientDialog?.TryClose();
            this._clientDialog = null;
        }

        // отключаем слушатель тика горения топлива
        UnregisterGameTickListener(_listenerId);

        // отключаем аниматор, если он есть
        if (this.Api.Side == EnumAppSide.Client && this.AnimUtil != null)
        {
            this.AnimUtil?.Dispose();
        }

        _mesh?.Dispose();
        _resultingShape = null;

        // очищаем ссылки на API
        _capi = null;
        _sapi = null;

    }

    /// <summary>Ступень кучи топлива в топке, 0 или 1–8. Сетка меняется только при смене ступени.</summary>
    private int FuelMeshSize()
    {
        var stack = Inventory[0].Itemstack;
        if (stack?.Collectible?.CombustibleProps == null)
            return 0;

        var size = (int)(stack.StackSize * 8f / stack.Collectible.MaxStackSize) + 1;
        return Math.Clamp(size, 1, 8);
    }

    /// <summary>
    /// Обработчик изменения слота инвентаря
    /// </summary>
    /// <param name="slotId"></param>
    public void OnSlotModified(int slotId)
    {
        if (slotId == 0)
        {
            if (Inventory[0].Itemstack != null && !Inventory[0].Empty &&
                Inventory[0].Itemstack.Collectible.CombustibleProps != null)
            {
                if (_fuelBurnTime == 0)
                    CanDoBurn();
            }
        }

        base.Block = this.Api.World.BlockAccessor.GetBlock(this.Pos);
        var fuelSize = FuelMeshSize();
        var redrawFuel = fuelSize != _shownFuelSize;
        _shownFuelSize = fuelSize;
        this.MarkDirty(redrawFuel);

        if (this.Api is ICoreClientAPI && this._clientDialog != null)
        {
            _clientDialog.Update(_genTemp, _fuelBurnTime);
        }

        var chunkatPos = this.Api.World.BlockAccessor.GetChunkAtBlockPos(this.Pos);
        if (chunkatPos == null)
            return;

        chunkatPos.MarkModified();
    }


    private static readonly Dictionary<float, Vec3f?> fuelMeshOffset = new()
    {
        { 180, new Vec3f(0.98f,0.2f,-1.37f) },
        { 270, new Vec3f(-1.37f,0.2f,-0.98f) },
        { 0, new Vec3f(-0.98f,0.2f,1.37f) },
        { 90, new Vec3f(1.37f,0.2f,0.98f) }
    };


    /// <summary>
    /// Обработчик тесселяции блока, добавляет мэш блока и мэш топлива, если он есть
    /// </summary>
    /// <param name="mesher"></param>
    /// <param name="tesselator"></param>
    /// <returns></returns>
    public override bool OnTesselation(ITerrainMeshPool mesher, ITesselatorAPI tesselator)
    {
        // Incomplete: только blueprint из MachineConstruct — без топлива и без обычного shape
        var construct = GetBehavior<MachineConstruct>();
        if (construct is { IsRenderingBlueprint: true })
            return base.OnTesselation(mesher, tesselator);

        base.OnTesselation(mesher, tesselator); // вызываем базовую логику тесселяции


        var stack = Inventory[0].Itemstack;
        var sizeFuel = 0; // размер топлива в генераторе

        if (stack != null && stack.Collectible!=null &&  stack.Collectible.CombustibleProps != null 
            && stack.Collectible.CombustibleProps.BurnDuration > 0)
        {
            // смотрим сколько топлива в генераторе
            sizeFuel = (int)(stack.StackSize * 8.0F / stack.Collectible.MaxStackSize) + 1;
            sizeFuel = Math.Clamp(sizeFuel, 1, 8); // ограничиваем размер топлива от 1 до 8
        }

        

        if (sizeFuel >= 1)
        {
            var rotY = Block.Shape.rotateY;
            if (!MeshData.TryGetValue((sizeFuel, rotY), out var fuelMesh))
            {
                // локальный mesh топлива (в model space «как south») → поворот как у блока → сдвиг в топку
                _capi?.Tesselator.TesselateShape(this.Block,
                    Vintagestory.API.Common.Shape.TryGet(Api,
                        "electricalprogressivebasics:shapes/block/termogenerator/toplivo/toplivo-" + sizeFuel + ".json"),
                    out fuelMesh);

                _capi?.TesselatorManager.ThreadDispose();

                if (fuelMesh != null)
                {
                    fuelMesh = fuelMesh.Clone();
                    // в shape включена south (к люку hatchBase на +Z); крутим как block shape
                    if (rotY != 0)
                        fuelMesh.Rotate(new Vec3f(0.5f, 0.5f, 0.5f), 0, rotY * GameMath.DEG2RAD, 0);

                    if (fuelMeshOffset.TryGetValue(rotY, out var offset) && offset != null)
                        fuelMesh.Translate(offset.X, offset.Y, offset.Z);

                    MeshData.TryAdd((sizeFuel, rotY), fuelMesh);
                }
            }

            if (fuelMesh != null)
            {
                mesher.AddMeshData(fuelMesh);
            }
        }


        // если анимации нет, то рисуем блок базовый
        if (AnimUtil?.activeAnimationsByAnimCode.Count == 0)
        {
            return false;
        }


        return true;  // не рисует базовый блок, если есть анимация
    }

    /// <summary>
    /// Обработчик тика горения топлива
    /// </summary>
    /// <param name="deltatime"></param>
    public void OnBurnTick(float deltatime)
    {
        Calculate_kpd();

        if (this.Api is ICoreServerAPI)
        {
            if (_fuelBurnTime > 0f)
            {
                _genTemp = ChangeTemperature(_genTemp, _maxTemp, deltatime);
                _fuelBurnTime -= deltatime; 
                if (_fuelBurnTime <= 0f)
                {
                    _fuelBurnTime = 0f;
                    _maxBurnTime = 0f;
                    _maxTemp = 20; // важно
                    if (!Inventory[0].Empty)
                        CanDoBurn();
                }
            }
            else
            {
                if (_genTemp != 20f)
                    _genTemp = ChangeTemperature(_genTemp, 20f, deltatime);
                CanDoBurn();
            }



            MarkDirty();
        }



        // обновляем диалоговое окно на клиенте
        if (this.Api != null && this.Api.Side == EnumAppSide.Client)
        {
            if (this._clientDialog != null)
                _clientDialog.Update(_genTemp, _fuelBurnTime);

            if(_genTemp>20)
                StartWorkingAnim();
            else
            {
                StopWorkingAnim();
            }

        }

    }



    /// <summary>
    /// Направление «назад» генератора (куда вешаются пластины).
    /// </summary>
    private BlockFacing GetPlateChainFacing()
    {
        if (Block.Variant != null && Block.Variant.TryGetValue("side", out var sideCode))
        {
            var side = BlockFacing.FromCode(sideCode);
            if (side != null)
                return side;
        }

        var rotY = Block.Shape?.rotateY ?? 0f;
        if (varRotate.TryGetValue(rotY, out var facing))
            return facing;

        return BlockFacing.NORTH;
    }

    /// <summary>
    /// Блок на позиции с разрешением meta-multiblock → контроллер.
    /// </summary>
    private static Vintagestory.API.Common.Block ResolveBlockAt(IBlockAccessor accessor, BlockPos pos,
        out BlockPos controlPos)
    {
        controlPos = pos;
        var block = accessor.GetBlock(pos);
        if (block is BlockMultiblock mb)
        {
            controlPos = mb.GetControlBlockPos(pos);
            block = accessor.GetBlock(controlPos);
        }

        return block;
    }

    /// <summary>
    /// Formed-термопластина (incomplete при сборке КПД не даёт).
    /// </summary>
    private static bool IsFormedTermoplastini(Vintagestory.API.Common.Block block)
    {
        if (block is not BlockTermoplastini)
            return false;
        // без state — legacy; с state — только formed
        if (!block.Variant.ContainsKey("state"))
            return true;
        return block.Variant["state"] == "formed";
    }

    /// <summary>
    /// Расчет КПД по цепочке formed-термопластин сзади генератора.
    /// </summary>
    public void Calculate_kpd()
    {
        if (Api == null)
            return;

        var accessor = Api.World.BlockAccessor;
        Kpd = 0f;
        HeightTermoplastin = 0;

        var facing = GetPlateChainFacing();
        if (!BlockTermoplastini.VarRotateOffset.TryGetValue(facing, out var baseOff) || baseOff == null)
            return;

        var maxPlates = KpdPerDistance.Length; // 10
        for (var level = 1; level <= maxPlates; level++)
        {
            var platePos = Pos.AddCopy(baseOff);
            if (facing == BlockFacing.NORTH)
                platePos = platePos.NorthCopy(level);
            else if (facing == BlockFacing.SOUTH)
                platePos = platePos.SouthCopy(level);
            else if (facing == BlockFacing.EAST)
                platePos = platePos.EastCopy(level);
            else if (facing == BlockFacing.WEST)
                platePos = platePos.WestCopy(level);
            else
                break;

            var plateBlock = ResolveBlockAt(accessor, platePos, out _);
            if (!IsFormedTermoplastini(plateBlock))
                break;

            Kpd += KpdPerDistance[level - 1];
            HeightTermoplastin = level;
        }
    }

    /// <summary>Сосед/пластина изменились — пересчитать КПД сразу (не ждать тик топлива).</summary>
    public void RefreshKpdFromNeighbours()
    {
        Calculate_kpd();
        MarkDirty(true);
    }




    /// <summary>
    /// Проверяет, можно ли сжечь топливо в генераторе
    /// </summary>
    private void CanDoBurn()
    {
        var fuelProps = FuelSlot.Itemstack?.Collectible?.CombustibleProps ?? null!;
        if (fuelProps == null)
            return;

        if (_fuelBurnTime > 0)
            return;

        if (fuelProps.BurnTemperature > 0f && fuelProps.BurnDuration > 0f)
        {
            _maxBurnTime = _fuelBurnTime = fuelProps.BurnDuration;
            _maxTemp = fuelProps.BurnTemperature;
            FuelStack.StackSize--;
            if (FuelStack.StackSize <= 0)
            {
                FuelStack = null!;
            }

            FuelSlot.MarkDirty();
            //MarkDirty(true);
        }
    }


    /// <summary>
    /// Изменяет температуру в зависимости от времени и разницы температур
    /// </summary>
    /// <param name="fromTemp"></param>
    /// <param name="toTemp"></param>
    /// <param name="deltaTime"></param>
    /// <returns></returns>
    private static float ChangeTemperature(float fromTemp, float toTemp, float deltaTime)
    {
        var diff = Math.Abs(fromTemp - toTemp);
        deltaTime += deltaTime * (diff / 28f);
        if (diff < deltaTime)
        {
            return toTemp;
        }

        if (fromTemp > toTemp)
        {
            deltaTime = -deltaTime;
        }

        if (Math.Abs(fromTemp - toTemp) < 1f)
        {
            return toTemp;
        }
        return fromTemp + deltaTime;
    }








    /// <summary>
    /// Обработчик нажатия правой кнопкой мыши по блоку, открывает диалоговое окно
    /// </summary>
    /// <param name="byPlayer"></param>
    /// <param name="blockSel"></param>
    /// <returns></returns>
    public override bool OnPlayerRightClick(IPlayer byPlayer, BlockSelection blockSel)
    {
        if (!StructureComplete)
            return true;

        // открываем диалоговое окно
        if (this.Api.Side == EnumAppSide.Client)
        {
            base.toggleInventoryDialogClient(byPlayer, delegate
            {
                this._clientDialog =
                    new GuiBlockEntityETermoGenerator(DialogTitle, Inventory, this.Pos, this._capi!, this);
                _clientDialog.Update(_genTemp, _fuelBurnTime);
                return this._clientDialog;
            });
        }
        return true;
    }




    /// <summary>
    /// При удалении блока, закрывает диалоговое окно и отключает электричество
    /// </summary>
    public override void OnBlockRemoved()
    {
        base.OnBlockRemoved();

        var electricity = ElectricalProgressive;

        if (electricity != null)
        {
            electricity.Connection = Facing.None;
        }


        MeshData?.Clear(); //не забываем очищать кэш мэша при выгрузке блока

        // закрываем диалоговое окно, если оно открыто
        if (this.Api is ICoreClientAPI && this._clientDialog != null)
        {
            this._clientDialog?.TryClose();
            this._clientDialog = null;
        }

        // отключаем слушатель тика горения топлива
        UnregisterGameTickListener(_listenerId);

        // отключаем аниматор, если он есть
        if (this.Api.Side == EnumAppSide.Client && this.AnimUtil != null)
        {
            this.AnimUtil?.Dispose();
        }

        _mesh?.Dispose();
        _resultingShape = null;

        // очищаем ссылки на API
        _capi = null;
        _sapi = null;
    }



    /// <summary>
    /// Сохраняет атрибуты
    /// </summary>
    /// <param name="tree"></param>
    public override void ToTreeAttributes(ITreeAttribute tree)
    {
        base.ToTreeAttributes(tree);
        ITreeAttribute invtree = new TreeAttribute();
        this._inventory.ToTreeAttributes(invtree);
        tree["inventory"] = invtree;
        tree.SetFloat("_genTemp", _genTemp);
        tree.SetInt("maxTemp", _maxTemp);
        tree.SetFloat("fuelBurnTime", _fuelBurnTime);
        tree.SetBytes("electricalprogressive:facing", SerializerUtil.Serialize(this._facing));
    }


    /// <summary>
    /// Загружает атрибуты 
    /// </summary>
    /// <param name="tree"></param>
    /// <param name="worldForResolving"></param>
    public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor worldForResolving)
    {
        base.FromTreeAttributes(tree, worldForResolving);
        this._inventory.FromTreeAttributes(tree.GetTreeAttribute("inventory"));
        if (Api != null)
            Inventory.AfterBlocksLoaded(this.Api.World);
        _genTemp = tree.GetFloat("_genTemp", 0);
        _maxTemp = tree.GetInt("maxTemp", 0);
        _fuelBurnTime = tree.GetFloat("fuelBurnTime", 0);

        if (Api != null && Api.Side == EnumAppSide.Client)
        {
            if (this._clientDialog != null)
                _clientDialog.Update(_genTemp, _fuelBurnTime);
            MarkDirty();
        }

        try
        {
            this._facing = SerializerUtil.Deserialize<Facing>(tree.GetBytes("electricalprogressive:facing"));
        }
        catch (Exception exception)
        {
            this.Api?.Logger.Error(exception.ToString());
        }
    }


    /// <summary>
    /// Получение информации о блоке 
    /// </summary>
    /// <param name="forPlayer"></param>
    /// <param name="dsc"></param>
    public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc)
    {
        base.GetBlockInfo(forPlayer, dsc);

        if (this.FuelStack == null)
            return;
        
        dsc.AppendLine(Lang.Get("Contents") + ": "+(object)this.FuelStack.StackSize +"x"+ (object)this.FuelStack.GetName());
        
    }

}