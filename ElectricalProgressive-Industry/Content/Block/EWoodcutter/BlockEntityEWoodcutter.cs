using ElectricalProgressive.Utils;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace ElectricalProgressive.Content.Block.EWoodcutter;

public class BlockEntityEWoodcutter : BlockEntityOpenableContainer
{
    private BlockPos? _currentTreePos;
    private Stack<BlockPos> _allTreePos = new();

    /// <summary>
    /// Радиус поиска деревьев
    /// </summary>
    /// <remarks>Больше радиуса посадки, чтобы гарантировать срубание деревьев больше 1 блока</remarks>
    private int _treeChopRadius;
    /// <summary>
    /// Радиус поиска летающих деревьев
    /// </summary>
    /// <remarks>Иногда деревья не полностью срубаются и остаются висеть в воздухе</remarks>
    private int _flyTreeRadius;

    public bool IsNotEnoughEnergy { get; set; }
    public int WoodTier { get; private set; }
    public int TreeResistance { get; private set; }
    public WoodcutterStage Stage { get; private set; }

    private BlockEntityAnimationUtil? AnimUtil => GetBehavior<BEBehaviorAnimatable>()?.animUtil;
    private MeshData? _armMesh;
    private Shape? _armShape;
    private bool _armReady;
    private string? _armClip;
    private int _plantReachClip;

    #region ElectricalProgressive

    public BEBehaviorElectricalProgressive? ElectricalProgressive => GetBehavior<BEBehaviorElectricalProgressive>();
    

    public const string AllEparamsKey = "electricalprogressive:allEparams";

    #endregion

    #region Inventory
    public override string InventoryClassName => "InvEWoodcutter";


    private InventoryEWoodcutter _inventory;

    /// <summary>
    /// SlotID: 0 = семена, 1-10 = выход (два ряда).
    /// </summary>
    public override InventoryBase Inventory => _inventory;

    public bool HasSeed => !_inventory[0].Empty;

    #endregion

    public BlockEntityEWoodcutter()
    {
        _inventory = new(null!);
    }

    public override void Initialize(ICoreAPI api)
    {
        base.Initialize(api);

        _treeChopRadius = MyMiniLib.GetAttributeInt(Block, "treeChopRadius", 5);
        _flyTreeRadius = MyMiniLib.GetAttributeInt(Block, "flyTreeRadius", 5);

        _inventory.Pos = Pos;
        _inventory.LateInitialize($"{InventoryClassName}-{Pos.X}/{Pos.Y}/{Pos.Z}", api);

        if (Api.Side.IsClient())
        {
            RegisterGameTickListener(UpdateArms, 100);
            return;
        }

        var canPlantAndChop = _treeChopRadius != 0;
        if (canPlantAndChop)
        {
            RegisterGameTickListener(StageWatcher, 500);
            RegisterGameTickListener(ChopTreeUpdate, 500);
        }

        if (canPlantAndChop && _flyTreeRadius != 0)
            RegisterGameTickListener(ChopFlyingTreeUpdate, 5000);
    }

    /// <summary>
    /// Покой — статичный меш. Пока клип играет — только аниматор, статику из чанка убираем.
    /// </summary>
    public override bool OnTesselation(ITerrainMeshPool mesher, ITesselatorAPI tesselator)
    {
        if (Api?.Side == EnumAppSide.Client)
            EnsureAnimator();

        base.OnTesselation(mesher, tesselator);

        var anims = AnimUtil?.activeAnimationsByAnimCode;
        return _armClip != null || (anims != null && anims.Count > 0);
    }

    private void EnsureAnimator()
    {
        if (_armReady || Api?.Side != EnumAppSide.Client || AnimUtil == null)
            return;

        try
        {
            var location = Block?.Shape?.Base?.Clone().WithPathPrefixOnce("shapes/").WithPathAppendixOnce(".json");
            var shape = location == null ? null : Shape.TryGet(Api, location);
            if (shape == null)
                return;

            _armMesh = AnimUtil.CreateMesh("ewoodcutter", shape, out _armShape, null);
            if (_armMesh == null)
                return;

            AnimUtil.InitializeAnimator("ewoodcutter", _armMesh, _armShape, new Vec3f(0, Block.Shape?.rotateY ?? 0f, 0f));
        }
        catch (Exception e)
        {
            Api.Logger.Error(e);
        }

        _armReady = true;
    }

    private void UpdateArms(float dt)
    {
        EnsureAnimator();
        if (AnimUtil?.animator == null)
            return;

        var powered = !IsNotEnoughEnergy;
        var planting = powered && Stage == WoodcutterStage.PlantTree;
        var chopping = powered && Stage == WoodcutterStage.ChopTree;
        var reach = 0;
        if (planting)
        {
            TryFindPlantingPosition(Pos, out var plantPos);
            reach = plantPos == null ? 1 : PlantReachBlocks(plantPos);
        }
        else if (chopping)
        {
            reach = ChopReachBlocks();
        }

        var want = chopping ? "chop" : planting ? "plant" : null;
        if (want == _armClip && reach == _plantReachClip)
            return;

        var wasDrawingAnim = _armClip != null;

        SetClip("plant1", planting);
        SetClip("plant2", planting && reach >= 2);
        SetClip("plant3", planting && reach >= 3);
        SetClip("reel", planting);
        SetClip("saw1", chopping);
        SetClip("saw2", chopping && reach >= 2);
        SetClip("saw3", chopping && reach >= 3);
        SetClip("spin", chopping);

        _armClip = want;
        _plantReachClip = reach;

        var nowDrawingAnim = want != null;
        if (wasDrawingAnim != nowDrawingAnim)
            MarkDirty(true);
    }

    private void SetClip(string code, bool play)
    {
        if (AnimUtil == null)
            return;

        var active = AnimUtil.activeAnimationsByAnimCode.ContainsKey(code);
        if (play && !active)
        {
            var slide = code is "plant1" or "plant2" or "plant3" or "saw1" or "saw2" or "saw3";
            AnimUtil.StartAnimation(new AnimationMetaData
            {
                Animation = code,
                Code = code,
                AnimationSpeed = code == "spin" ? 1.15f : code == "reel" ? 0.85f : code == "gears" ? 0.4f : slide ? 0.55f : 0.65f,
                EaseInSpeed = code is "spin" or "reel" or "gears" ? 8f : slide ? 1.4f : 2.5f,
                EaseOutSpeed = code is "spin" or "reel" or "gears" ? 4f : slide ? 1.4f : 2.5f,
                Weight = 1,
                BlendMode = code is "spin" or "reel" or "gears"
                    ? EnumAnimationBlendMode.Average
                    : EnumAnimationBlendMode.Add
            });
        }
        else if (!play && active)
        {
            AnimUtil.StopAnimation(code);
        }
    }

    /// <summary>
    /// Отслеживает состояние лесоруба и управляет переходами между стадиями
    /// </summary>
    private void StageWatcher(float dt)
    {
        // Уже нашли крону: дорубаем её, даже если нижнее бревно уже снято.
        if (_allTreePos.Count > 0)
        {
            ChangeStage(WoodcutterStage.ChopTree);
            return;
        }

        var newTreePos = default(BlockPos?);

        // Если сейчас нет дерева на рубку и не нашли новое, то занимаемся посадкой или ожиданием
        if (_currentTreePos is null && !TryFindWorkTree(out newTreePos))
        {
            // Придется постоянно искать саженцы, чтобы корректно отрабатывать стадии сна и ожидания роста
            var (canPlantSapling, anySaplingExists) = TryFindPlantingPosition(Pos, out var plantPos);

            // Если есть семена и есть куда сажать, то сажаем
            if (HasSeed && canPlantSapling && !IsNotEnoughEnergy)
            {
                var now = Api.World.ElapsedMilliseconds;
                var reach = PlantReachBlocks(plantPos!);
                if (Stage != WoodcutterStage.PlantTree)
                {
                    _plantRow = reach;
                    _plantAtMs = now + PlantSegmentMs(reach) + PlantDwellMs;
                    ChangeStage(WoodcutterStage.PlantTree);
                    return;
                }

                if (now < _plantAtMs)
                    return;

                PlantSapling(plantPos!);

                var (canMore, _) = TryFindPlantingPosition(Pos, out var nextPos);
                if (HasSeed && canMore && nextPos != null)
                {
                    var nextReach = PlantReachBlocks(nextPos);
                    var extra = nextReach > _plantRow ? PlantSegmentMs(nextReach) : 0;
                    _plantAtMs = now + extra + PlantDwellMs;
                    _plantRow = nextReach;
                    MarkDirty();
                    return;
                }

                ChangeStage(WoodcutterStage.None);
                return;
            }

            // Если сажать нечего или не было места, но есть хоть один саженец, то ждем роста
            if (anySaplingExists)
            {
                ChangeStage(WoodcutterStage.WaitFullGrowth);
                return;
            }

            // Если нет семян, места или ничего не растет, то спим
            ChangeStage(WoodcutterStage.None);
            return;
        }

        if (_currentTreePos is not null)
        {
            var currentTreeBlock = Api.World.BlockAccessor.GetBlock(_currentTreePos);
            if (currentTreeBlock.Id == 0 || currentTreeBlock is BlockSapling)
            {
                // Обнуляем позицию дерева, если она стала не актуальной
                _currentTreePos = null;
                Stage = WoodcutterStage.None;

                MarkDirty();
                return;
            }

            // Если можем срубить текущее дерево, то рубим
            if (CanBreakBlock(currentTreeBlock))
            {
                ChangeStage(WoodcutterStage.ChopTree);
                return;
            }
        }

        // Если позиции совпадают, но мы не можем срубить текущее, то спим
        if (newTreePos is null || _currentTreePos == newTreePos)
        {
            ChangeStage(WoodcutterStage.None);
            return;
        }

        var newTreeBlock = Api.World.BlockAccessor.GetBlock(newTreePos);
        // Если и новую позицию не можем срубить, то это очень странно...
        if (!CanBreakBlock(newTreeBlock))
        {
            ChangeStage(WoodcutterStage.None);
            return;
        }

        // Можем начинать срубать новое дерево
        _currentTreePos = newTreePos;
        Stage = WoodcutterStage.ChopTree;

        MarkDirty();
    }

    private void ChangeStage(WoodcutterStage newStage)
    {
        if (newStage == Stage)
            return;

        Stage = newStage;

        MarkDirty();
    }

    /// <summary>
    /// Делянка 3×3 прямо перед корпусом. Первый ряд — сразу за передней гранью 3×3.
    /// </summary>
    /// <returns>canPlantSapling - Есть свободное место <br/> anySaplingExists - Есть хотя бы 1 саженец</returns>
    private (bool canPlantSapling, bool anySaplingExists) TryFindPlantingPosition(BlockPos centerPos, out BlockPos? plantPos)
    {
        plantPos = null!;

        var canPlantSapling = false;
        var anySaplingExists = false;

        var blockAccessor = Api.World.BlockAccessor;
        var front = BlockFacing.NORTH;
        if (Block.Variant != null && Block.Variant.ContainsKey("side"))
            front = BlockFacing.FromCode(Block.Variant["side"]) ?? BlockFacing.NORTH;

        var fx = front.Normali.X;
        var fz = front.Normali.Z;
        var rightX = -fz;
        var rightZ = fx;

        foreach (var depth in new[] { 2, 3, 4 })
        {
            var rowHasEmpty = false;
            BlockPos? rowFirst = null;

            foreach (var lateral in new[] { 0, -1, 1 })
            {
                var dx = fx * depth + rightX * lateral;
                var dz = fz * depth + rightZ * lateral;
                var candidate = centerPos.AddCopy(dx, 0, dz);

                var block = blockAccessor.GetBlock(candidate);
                if (block.Id != 0)
                {
                    var isSapling = block is BlockSapling
                         || block.Class == "BlockSapling"
                         || (block.Attributes?.KeyExists("treeGen") ?? false);
                    if (isSapling)
                        anySaplingExists = true;

                    continue;
                }

                var underBlock = blockAccessor.GetBlock(candidate.DownCopy());
                if (underBlock.Fertility <= 0)
                    continue;

                rowHasEmpty = true;
                rowFirst ??= candidate;
            }

            // Сначала вся линия ближайшего ряда, потом следующий.
            if (rowHasEmpty && !canPlantSapling)
            {
                plantPos = rowFirst;
                canPlantSapling = true;
            }
        }

        return (canPlantSapling, anySaplingExists);
    }

    private const int PlantDwellMs = 700;
    private int _plantRow;

    /// <summary>
    /// Ряд 1/2/3 делянки — выезд на 1/2/3 блока, чтобы барабан встал над линией.
    /// </summary>
    private int PlantReachBlocks(BlockPos plantPos)
    {
        var front = BlockFacing.NORTH;
        if (Block.Variant != null && Block.Variant.ContainsKey("side"))
            front = BlockFacing.FromCode(Block.Variant["side"]) ?? BlockFacing.NORTH;

        var along = (plantPos.X - Pos.X) * front.Normali.X + (plantPos.Z - Pos.Z) * front.Normali.Z;
        return GameMath.Clamp(along - 1, 1, 3);
    }

    private static int PlantSegmentMs(int reach) => reach switch
    {
        3 => 2400,
        2 => 2400,
        _ => 2200
    };

    private int ChopReachBlocks()
    {
        var tree = _currentTreePos;
        if (tree == null)
            TryFindWorkTree(out tree);
        return tree == null ? 1 : PlantReachBlocks(tree);
    }

    /// <summary>
    /// Ищет ближайшее дерево или саженец в радиусе <see cref="_treeChopRadius"/> блоков на том же уровне Y
    /// </summary>
    private bool TryFindNearbyTree(BlockPos centerPos, out BlockPos treePos)
    {
        treePos = null!;

        var blockAccessor = Api.World.BlockAccessor;
        var radius = _treeChopRadius;
        var closestDist = double.MaxValue;

        for (var dx = -radius; dx <= radius; dx++)
        {
            for (var dz = -radius; dz <= radius; dz++)
            {
                var candidate = centerPos.AddCopy(dx, 0, dz);
                if (InFootprint(candidate))
                    continue;

                var block = blockAccessor.GetBlock(candidate);
                if (block.Id == 0)
                    continue;

                if (!CanBreakBlock(block))
                    continue;

                // Вычисление расстояния по горизонтали
                var dist = Math.Sqrt(dx * dx + dz * dz);
                if (!(dist < closestDist))
                    continue;

                closestDist = dist;
                treePos = candidate;
            }
        }

        return treePos != null;
    }

    /// <summary>
    /// Корпус занимает 3×3 по горизонтали и 2 блока в высоту вокруг Pos.
    /// </summary>
    private bool InFootprint(BlockPos p)
    {
        var dx = p.X - Pos.X;
        var dy = p.Y - Pos.Y;
        var dz = p.Z - Pos.Z;
        return dx is >= -1 and <= 1 && dz is >= -1 and <= 1 && dy is >= 0 and <= 1;
    }

    /// <summary>
    /// Сначала ствол на своём уровне, потом повисшие брёвна выше. Иначе после первого блока ствол остаётся в воздухе и поиск его больше не видит.
    /// </summary>
    private bool TryFindWorkTree(out BlockPos treePos)
    {
        if (TryFindNearbyTree(Pos, out treePos))
            return true;

        var height = Math.Max(_flyTreeRadius, _treeChopRadius);
        for (var y = 1; y <= height; y++)
        {
            if (TryFindNearbyTree(Pos.AddCopy(0, y, 0), out treePos))
                return true;
        }

        treePos = null!;
        return false;
    }

    /// <summary>
    /// Сажает саженец в указанной позиции
    /// </summary>
    private void PlantSapling(BlockPos pos)
    {
        if (Api.Side.IsClient())
            return;

        if (IsNotEnoughEnergy || !HasSeed)
            return;

        if (_inventory[0]?.Itemstack?.Collectible is not ItemTreeSeed treeSeed)
            return;

        var treeType = treeSeed.Variant["type"];
        var saplingBlock = Api.World.GetBlock(AssetLocation.Create("sapling-" + treeType + "-free", treeSeed.Code.Domain));
        if (saplingBlock == null)
            return;

        Api.World.BlockAccessor.SetBlock(
            saplingBlock.Id,
            pos,
            _inventory[0].Itemstack
        );
        Api.World.PlaySoundAt(saplingBlock.Sounds.Place.Location, pos.X, pos.Y, pos.Z);

        _inventory[0].TakeOut(1);
        _inventory[0].MarkDirty();
    }

    /// <summary>Когда рука дораскладывается и только тогда кладёт семя.</summary>
    private long _plantAtMs;
    private long _chopAtMs;

    /// <summary>
    /// Обрабатывает процесс рубки дерева
    /// </summary>
    private void ChopTreeUpdate(float dt)
    {
        if (Stage != WoodcutterStage.ChopTree)
            return;

        var behavior = GetBehavior<BEBehaviorEWoodcutter>();
        var request = behavior?.getPowerRequest() ?? 0f;
        var got = behavior?.getPowerReceive() ?? 0f;
        // Сеть ещё не отдала первый пакет: PowerSetting с прошлого тика может быть 0 при живой линии.
        if (request > 0f && got < 1f && IsNotEnoughEnergy)
            return;

        if (_currentTreePos != null && _allTreePos.Count == 0)
        {
            _allTreePos = FindTree(Api.World, _currentTreePos, out var resistance, out var woodTier);

            TreeResistance = resistance;
            WoodTier = woodTier;

            MarkDirty();

            // Если FindTree не нашел дерево, то скорее всего это бревна поставленные игроком.
            if (_allTreePos.Count == 0)
            {
                var singleTree = Api.World.BlockAccessor.GetBlock(_currentTreePos);
                if (singleTree.Id != 0)
                    BreakBlockAndCollect(singleTree, _currentTreePos, 1f);

                _currentTreePos = null;
            }

            request = behavior?.getPowerRequest() ?? request;
            _chopAtMs = Api.World.ElapsedMilliseconds + PlantSegmentMs(ChopReachBlocks()) + PlantDwellMs;
        }

        if (Api.World.ElapsedMilliseconds < _chopAtMs)
            return;

        // Как топор: всё найденное дерево падает сразу, не по одному блоку.
        while (_allTreePos.TryPop(out var pos))
        {
            var block = Api.World.BlockAccessor.GetBlock(pos);
            if (block.BlockMaterial == EnumBlockMaterial.Air)
                continue;

            var isBranchy = block.Code.Path.Contains("branchy");
            var isLeaves = block.BlockMaterial == EnumBlockMaterial.Leaves;
            var dropMultiplier = isLeaves ? 0.8f : isBranchy ? 0.9f : 1f;
            BreakBlockAndCollect(block, pos, dropMultiplier);
        }

        ResetChoppingState();
    }

    /// <summary>
    /// Ищет и рубит "летающие" деревья 
    /// </summary>
    private void ChopFlyingTreeUpdate(float dt)
    {
        if (Stage == WoodcutterStage.ChopTree || IsNotEnoughEnergy)
            return;

        var centerPos = Pos.Copy();
        var radius = _flyTreeRadius;

        for (var y = 1; y <= radius; y++)
        {
            var yOffsetPos = centerPos.AddCopy(0, y, 0);

            if (TryFindNearbyTree(yOffsetPos, out var existTreePos))
            {
                _currentTreePos = existTreePos;
                Stage = WoodcutterStage.ChopTree;
                MarkDirty();
                break;
            }
        }
    }

    /// <summary>
    /// Сбрасывает состояние рубки
    /// </summary>
    private void ResetChoppingState()
    {
        Stage = WoodcutterStage.None;
        TreeResistance = WoodTier = 0;
        _currentTreePos = null;

        MarkDirty();
    }

    /// <summary>
    /// Разрушает блок и собирает дроп
    /// </summary>
    private void BreakBlockAndCollect(Vintagestory.API.Common.Block block, BlockPos pos, float dropQuantityMultiplier = 1f)
    {
        if (Api.Side.IsClient())
            return;

        var drops = block.GetDrops(Api.World, pos, null, dropQuantityMultiplier);
        if (drops == null)
            return;

        foreach (var stack in drops)
        {
            if (stack == null)
                continue;

            var remainingStack = stack.Clone();
            if (!TryPutStackToInventory(remainingStack))
                Api.World.SpawnItemEntity(remainingStack, pos.ToVec3d());
        }

        block.SpawnBlockBrokenParticles(pos);
        Api.World.BlockAccessor.SetBlock(0, pos);
        if (block.Sounds != null && block.Sounds.Break.Location != null)
            Api.World.PlaySoundAt(block.Sounds.Break.Location, pos, 0, null, false, 16);
    }

    /// <summary>
    /// Пытается поместить стак в инвентарь
    /// </summary>
    private bool TryPutStackToInventory(ItemStack stack)
    {
        var isSeed = stack.Collectible.Code.Path.Contains("seed");
        var startSlot = isSeed ? 0 : 1;

        for (var i = startSlot; i < _inventory.Count; i++)
        {
            var slot = _inventory[i];

            // Для семян проверяем только слот 0
            if (isSeed && i != 0)
                continue;

            if (slot.Empty)
            {
                slot.Itemstack = stack.Clone();
                slot.MarkDirty();
                return true;
            }

            if (!slot.Itemstack.Collectible.Equals(slot.Itemstack, stack, GlobalConstants.IgnoredStackAttributes))
                continue;

            var availableSpace = slot.Itemstack.Collectible.MaxStackSize - slot.Itemstack.StackSize;
            if (availableSpace <= 0)
                continue;

            var moveAmount = Math.Min(stack.StackSize, availableSpace);
            if (moveAmount == 0)
                continue;

            slot.Itemstack.StackSize += moveAmount;
            stack.StackSize -= moveAmount;

            slot.MarkDirty();

            if (stack.StackSize <= 0)
                return true;
        }

        return false;
    }

    /// <summary>
    /// Может ли блок быть срублен
    /// </summary>
    private bool CanBreakBlock([NotNullWhen(true)] Vintagestory.API.Common.Block? block)
    {
        if (block?.Attributes is null || block.Id == 0)
            return false;

        var treeFellingGroupCode = block.Attributes["treeFellingGroupCode"].AsString();
        if (treeFellingGroupCode is null)
            return false;

        var spreadIndex = block.Attributes["treeFellingGroupSpreadIndex"].AsInt(0);
        if (spreadIndex < 2)
            return false;

        if (!block.Attributes["treeFellingCanChop"].AsBool(true))
            return false;

        return true;
    }

    #region BlockEntityCode

    public override bool OnPlayerRightClick(IPlayer byPlayer, BlockSelection blockSel)
    {
        if (Api.Side.IsClient())
        {
            toggleInventoryDialogClient(byPlayer, delegate
            {
                invDialog = new GuiBlockEntityEWoodcutter(_inventory, Pos, Api as ICoreClientAPI);
                return invDialog;
            });
        }

        return true;
    }

    public override void OnBlockPlaced(ItemStack? byItemStack = null)
    {
        base.OnBlockPlaced(byItemStack);

        if (ElectricalProgressive == null || byItemStack is null)
            return;

        //задаем электрические параметры блока/проводника
        LoadEProperties.Load(this.Block, this);
    }

    public override void OnBlockRemoved()
    {
        base.OnBlockRemoved();

        if (invDialog is not null)
        {
            invDialog?.TryClose();
            invDialog?.Dispose();
            invDialog = null;
        }

        if (ElectricalProgressive != null)
            ElectricalProgressive.Connection = Facing.None;
    }

    /// <summary>
    /// Сохраняет атрибуты
    /// </summary>
    /// <param name="tree"></param>
    public override void ToTreeAttributes(ITreeAttribute tree)
    {
        base.ToTreeAttributes(tree);

        var inventoryTree = new TreeAttribute();
        _inventory.ToTreeAttributes(inventoryTree);
        tree["_inventory"] = inventoryTree;

        tree.SetInt("stage", (int)Stage);
        tree.SetInt("woodTier", WoodTier);
        tree.SetInt("treeResistance", TreeResistance);
        tree.SetBool("isNotEnoughEnergy", IsNotEnoughEnergy);

        if (_currentTreePos != null)
            tree.SetBlockPos("currentTreePos", _currentTreePos);
    }


    /// <summary>
    /// Загружает атрибуты 
    /// </summary>
    /// <param name="tree"></param>
    /// <param name="worldForResolving"></param>
    public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor worldForResolving)
    {
        base.FromTreeAttributes(tree, worldForResolving);

        var invTree = tree.GetTreeAttribute("_inventory");
        if (invTree != null)
            _inventory.FromTreeAttributes(invTree);
        if (Api != null)
            _inventory.AfterBlocksLoaded(worldForResolving);

        Stage = (WoodcutterStage)tree.GetInt("stage");
        WoodTier = tree.GetInt("woodTier");
        TreeResistance = tree.GetInt("treeResistance");
        IsNotEnoughEnergy = tree.GetBool("isNotEnoughEnergy");
        _currentTreePos = tree.GetBlockPos("currentTreePos");
    }

    #endregion

    #region AxeCode

    const int LeafGroups = 7;

    /// <summary>
    /// Resistance is based on 1 for leaves, 2 for branchy leaves, and 4-8 for logs depending on woodTier.
    /// WoodTier is 3 for softwoods (Janka hardness up to about 1000), 4 for temperate hardwoods (Janka hardness 1000-2000), 5 for tropical hardwoods (Janka hardness 2000-3000), and 6 for ebony (Janka hardness over 3000)
    /// </summary>
    /// <param name="world"></param>
    /// <param name="startPos"></param>
    /// <param name="resistance"></param>
    /// <param name="woodTier"></param>
    /// <returns></returns>
    public Stack<BlockPos> FindTree(IWorldAccessor world, BlockPos startPos, out int resistance, out int woodTier)
    {
        var queue = new Queue<Vec4i>();
        var leafqueue = new Queue<Vec4i>();
        var checkedPositions = new HashSet<BlockPos>();
        var foundPositions = new Stack<BlockPos>();
        resistance = 0;
        woodTier = 0;

        var block = world.BlockAccessor.GetBlock(startPos);
        if (block.Code == null)
            return foundPositions;

        var treeFellingGroupCode = block.Attributes?["treeFellingGroupCode"].AsString();
        var spreadIndex = block.Attributes?["treeFellingGroupSpreadIndex"].AsInt(0) ?? 0;
        if (block.Attributes?["treeFellingCanChop"].AsBool(true) == false)
            return foundPositions;

        var bh = EnumTreeFellingBehavior.Chop;

        if (block is ICustomTreeFellingBehavior ctfbh)
        {
            bh = ctfbh.GetTreeFellingBehavior(startPos, null, spreadIndex);
            if (bh == EnumTreeFellingBehavior.NoChop)
            {
                resistance = foundPositions.Count;
                return foundPositions;
            }
        }

        // Must start with a log
        if (spreadIndex < 2)
            return foundPositions;

        if (treeFellingGroupCode == null)
            return foundPositions;

        queue.Enqueue(new(startPos, spreadIndex));
        checkedPositions.Add(startPos);
        var adjacentLeafGroupsCounts = new int[LeafGroups];

        while (queue.Count > 0)
        {
            var pos = queue.Dequeue();
            foundPositions.Push(new(pos.X, pos.Y, pos.Z));   // dimension-correct because pos.Y contains the dimension
            resistance += pos.W + 1;      // leaves -> 1; branchyleaves -> 2; softwood -> 4 etc.

            if (woodTier == 0)
                woodTier = pos.W;

            if (foundPositions.Count > 10000)
                break;

            block = world.BlockAccessor.GetBlockRaw(pos.X, pos.Y, pos.Z, BlockLayersAccess.Solid);
            if (block is ICustomTreeFellingBehavior ctfbhh)
                bh = ctfbhh.GetTreeFellingBehavior(startPos, null, spreadIndex);

            if (bh == EnumTreeFellingBehavior.NoChop)
                continue;

            onTreeBlock(pos,
                world.BlockAccessor,
                checkedPositions,
                startPos,
                bh == EnumTreeFellingBehavior.ChopSpreadVertical,
                treeFellingGroupCode,
                queue,
                leafqueue,
                adjacentLeafGroupsCounts);
        }

        // Find which is the most prevalent of the 7 possible adjacentLeafGroups
        var maxCount = 0;
        var maxI = -1;
        for (var i = 0; i < adjacentLeafGroupsCounts.Length; i++)
        {
            if (adjacentLeafGroupsCounts[i] > maxCount)
            {
                maxCount = adjacentLeafGroupsCounts[i];
                maxI = i;
            }
        }

        // If we found adjacentleaves using the leafgroup system, update the treeFellingGroupCode for the leaves search, using the most commonly found group
        // The purpose of this is to avoid chopping the "wrong" leaf in those cases where trees are growing close together and one of tree 2's leaves is the first leaf found when chopping tree 1
        if (maxI >= 0)
            treeFellingGroupCode = (maxI + 1) + treeFellingGroupCode;

        while (leafqueue.Count > 0)
        {
            var pos = leafqueue.Dequeue();
            foundPositions.Push(new(pos.X, pos.Y, pos.Z));   // dimension-correct because pos.Y contains the dimension
            resistance += pos.W + 1;      // leaves -> 1; branchyleaves -> 2; softwood -> 4 etc.
            if (foundPositions.Count > 10000)
                break;


            onTreeBlock(pos, world.BlockAccessor, checkedPositions, startPos, bh == EnumTreeFellingBehavior.ChopSpreadVertical, treeFellingGroupCode, leafqueue, null!, null!);
        }

        return foundPositions;
    }

    private void onTreeBlock(
        Vec4i pos,
        IBlockAccessor blockAccessor,
        HashSet<BlockPos> checkedPositions,
        BlockPos startPos,
        bool chopSpreadVertical,
        string treeFellingGroupCode,
        Queue<Vec4i> queue,
        Queue<Vec4i> leafqueue,
        int[] adjacentLeaves
    )
    {
        Queue<Vec4i> outqueue;
        for (var i = 0; i < Vec3i.DirectAndIndirectNeighbours.Length; i++)
        {
            var facing = Vec3i.DirectAndIndirectNeighbours[i];
            var neibPos = new BlockPos(pos.X + facing.X, pos.Y + facing.Y, pos.Z + facing.Z);

            if (checkedPositions.Contains(neibPos))
                continue;

            var hordist = GameMath.Sqrt(neibPos.HorDistanceSqTo(startPos.X, startPos.Z));
            var vertdist = (neibPos.Y - startPos.Y);

            // "only breaks blocks inside an upside down square base pyramid"
            var horFactor = chopSpreadVertical ? 0.5f : 2;
            if (hordist - 1 >= horFactor * vertdist)
                continue;

            var block = blockAccessor.GetBlock(neibPos, BlockLayersAccess.Solid);
            if (block.Code == null || block.Id == 0)
                continue;   // Skip air blocks

            var ngcode = block.Attributes?["treeFellingGroupCode"].AsString();

            // Only break the same type tree blocks
            if (ngcode != treeFellingGroupCode)
            {
                if (ngcode == null || leafqueue == null)
                    continue;

                // Leaves now can carry treeSubType value of 1-7 therefore do a separate check for the leaves
                if (block.BlockMaterial == EnumBlockMaterial.Leaves && ngcode.Length == treeFellingGroupCode.Length + 1 && ngcode.EndsWithOrdinal(treeFellingGroupCode))
                {
                    outqueue = leafqueue;
                    var leafGroup = GameMath.Clamp(ngcode[0] - '0', 1, 7);
                    adjacentLeaves[leafGroup - 1]++;
                }
                else
                    continue;
            }
            else
                outqueue = queue;

            // Only spread from "high to low". i.e. spread from log to leaves, but not from leaves to logs
            var nspreadIndex = block.Attributes?["treeFellingGroupSpreadIndex"].AsInt(0) ?? 0;
            if (pos.W < nspreadIndex)
                continue;

            checkedPositions.Add(neibPos);

            if (chopSpreadVertical && !facing.Equals(0, 1, 0) && nspreadIndex > 0)
                continue;

            outqueue.Enqueue(new(neibPos, nspreadIndex));
        }
    }

    #endregion

    public enum WoodcutterStage
    {
        None = 0,

        PlantTree,

        WaitFullGrowth,

        ChopTree
    }
}