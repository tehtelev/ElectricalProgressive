using ElectricalProgressive.RecipeSystem;
using ElectricalProgressive.RecipeSystem.Recipe;
using ElectricalProgressive.Utils;
using System;
using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;
using MachineConstruct = global::ElectricalProgressive.Construction.BEBehaviorMachineConstruct;

namespace ElectricalProgressive.Content.Block.ECrusher
{
    public class BlockEntityECrusher : BlockEntityGenericTypedContainer, ITexPositionSource
    {
        // Конфигурация
        internal InventoryCrusher inventory;
        private GuiDialogCrusher _clientDialog;
        public override string InventoryClassName => "ecrusher";
        private readonly int _maxConsumption;
        private ICoreClientAPI _capi;
        private bool _wasCraftingLastTick;

        // Состояние крафта
        public CrusherRecipe CurrentRecipe;
        public string CurrentRecipeName;
        public float RecipeProgress;
        
        /// <summary>
        /// Накопленная энергия для текущего рецепта (целые единицы)
        /// </summary>
        public int AccumulatedEnergy { get; set; }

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
                // Нет construction — всегда «собрана»
                return true;
            }
            set { /* совместимость; состояние в BEBehaviorMachineConstruct */ }
        }

        public bool IsFormed => Block?.Variant?["state"] == "formed";

        public bool IsConstructionComplete
        {
            get
            {
                var construct = GetBehavior<MachineConstruct>();
                return construct?.IsConstructionComplete ?? true;
            }
        }

        // Слоты (1 вход, 1 основной выход, 1 бонусный выход)
        public ItemSlot InputSlot => inventory[0];
        public ItemSlot OutputSlotMain => inventory[1];
        public ItemSlot OutputSlotBonus => inventory[2];
        public override string DialogTitle => Lang.Get("ecrusher-title-gui");
        public override InventoryBase Inventory => inventory;

        private static MeshData? _mesh;
        private static Shape? _resultingShape;
        private BlockEntityAnimationUtil AnimUtil => GetBehavior<BEBehaviorAnimatable>()?.animUtil;
        private bool _animatorReadyForFormed;
        private int _lastSoundFrame = -1;
        private long _lastAnimationCheckTime;

        // Новые поля для системы мешей (как в холодильнике)
        private MeshData?[] _meshes;
        private Shape? _nowTesselatingShape;
        private CollectibleObject _nowTesselatingObj;

        //------------------------------------------------------------------------------------------------------------------
        // Электрические параметры
        private Facing _facing = Facing.None;
        public BEBehaviorElectricalProgressive ElectricalProgressive => GetBehavior<BEBehaviorElectricalProgressive>();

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

        //----------------------------------------------------------------------------------------------------------------------------

        private AssetLocation _soundCrusher;

        public BlockEntityECrusher()
        {
            _maxConsumption = MyMiniLib.GetAttributeInt(Block, "maxConsumption", 100);
            this.inventory = new InventoryCrusher(3, InventoryClassName, (string)null, (ICoreAPI)null, null, this);
            inventory.SlotModified += OnSlotModified;
        }

        /// <summary>
        /// Добавить энергию для обработки рецепта
        /// </summary>
        public void AddEnergy(int amount)
        {
            if (!StructureComplete)
                return;

            if (CurrentRecipe == null || InputSlot.Empty)
                return;
    
            if (amount <= 0)
                return;
        
            // Ограничиваем добавление энергии, чтобы не перескочить через лимит
            int maxNeeded = (int)CurrentRecipe.EnergyOperation - AccumulatedEnergy;
            if (maxNeeded <= 0)
            {
                // Если уже накоплено достаточно для крафта - завершаем его
                while (AccumulatedEnergy >= CurrentRecipe.EnergyOperation && HasRequiredItems())
                {
                    AccumulatedEnergy -= (int)CurrentRecipe.EnergyOperation;
                    ProcessCompletedCraft();
            
                    if (!HasRequiredItems() || CurrentRecipe == null)
                        break;
                }
                return;
            }
    
            int energyToAdd = Math.Min(amount, maxNeeded);
            AccumulatedEnergy += energyToAdd;
    
            // Обновляем прогресс для UI
            if (CurrentRecipe != null && CurrentRecipe.EnergyOperation > 0)
            {
                RecipeProgress = AccumulatedEnergy / (float)CurrentRecipe.EnergyOperation;
                UpdateState(RecipeProgress);
            }
    
            // Проверяем, не накопилось ли достаточно для завершения
            if (AccumulatedEnergy >= CurrentRecipe.EnergyOperation)
            {
                while (AccumulatedEnergy >= CurrentRecipe.EnergyOperation && HasRequiredItems())
                {
                    AccumulatedEnergy -= (int)CurrentRecipe.EnergyOperation;
                    ProcessCompletedCraft();
            
                    if (!HasRequiredItems() || CurrentRecipe == null)
                        break;
                }
            }
    
            MarkDirty();
        }

        public override void Initialize(ICoreAPI api)
        {
            base.Initialize(api);
            this.inventory.LateInitialize(InventoryClassName + "-" + this.Pos.X.ToString() + "/" + this.Pos.Y.ToString() + "/" + this.Pos.Z.ToString(), api);
            this.RegisterGameTickListener(new Action<float>(this.Every1000Ms), 1000);

            if (api.Side == EnumAppSide.Client)
            {
                _capi = api as ICoreClientAPI;

                // Инициализируем массив мешей как в холодильнике
                _meshes = new MeshData[this.inventory.Count];

                // Подписываемся на изменения инвентаря
                this.inventory.SlotModified += slotId =>
                {
                    UpdateMeshes();
                };

                // Первоначальное создание мешей
                UpdateMeshes();

                _soundCrusher = new AssetLocation("electricalprogressiveindustry:sounds/ecrusher/crusher.ogg");

                this.RegisterGameTickListener(CrushFxTick, 80);
                this.RegisterGameTickListener(new Action<float>(this.CheckAnimationFrame), 50);
                EnsureAnimatorReady();
                UpdateMeshes();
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
            if (Api is ICoreClientAPI)
                _clientDialog?.Update(RecipeProgress);

            if (slotid == 0) // Если изменился входной слот
            {
                RecipeProgress = 0f;
                AccumulatedEnergy = 0;
                UpdateState(RecipeProgress);
            }

            if (slotid == 0 && Api.Side == EnumAppSide.Client)
            {
                UpdateMesh(0);
            }

            MarkDirty();
        }

        public TextureAtlasPosition this[string textureCode]
        {
            get
            {
                var assetLocation = default(AssetLocation?);

                if (_nowTesselatingObj is Vintagestory.API.Common.Item item)
                {
                    if (item.Textures.TryGetValue(textureCode, out var compositeTexture))
                    {
                        assetLocation = compositeTexture.Baked.BakedName;
                    }
                    else if (item.Textures.TryGetValue("all", out compositeTexture))
                    {
                        assetLocation = compositeTexture.Baked.BakedName;
                    }
                }
                else if (_nowTesselatingObj is Vintagestory.API.Common.Block block)
                {
                    if (block.Textures.TryGetValue(textureCode, out var compositeTexture))
                    {
                        assetLocation = compositeTexture.Baked.BakedName;
                    }
                    else if (block.Textures.TryGetValue("all", out compositeTexture))
                    {
                        assetLocation = compositeTexture.Baked.BakedName;
                    }
                }

                if (assetLocation == null && _nowTesselatingShape != null)
                {
                    _nowTesselatingShape.Textures.TryGetValue(textureCode, out assetLocation);
                }

                if (assetLocation == null)
                {
                    var domain = _nowTesselatingObj.Code.Domain;
                    assetLocation = new(domain, "textures/item/" + textureCode);
                    Api.World.Logger.Warning("Текстура {0} не найдена в текстурах предмета или формы, используется путь: {1}", textureCode, assetLocation);
                }

                return GetOrCreateTexPos(assetLocation);
            }
        }

        private TextureAtlasPosition? GetOrCreateTexPos(AssetLocation texturePath)
        {
            var textureAtlasPosition = _capi.BlockTextureAtlas[texturePath];
            if (textureAtlasPosition != null)
                return textureAtlasPosition;

            var pos = texturePath.Path.IndexOf("++");
            if (pos >= 0)
                texturePath.Path = texturePath.Path.Substring(0, pos);

            var asset = _capi.Assets.TryGet(texturePath.Clone().WithPathPrefixOnce("textures/").WithPathAppendixOnce(".png"));
            if (asset != null)
            {
                _capi.BlockTextureAtlas.GetOrInsertTexture(texturePath, out var num, out textureAtlasPosition, null, 0.005f);
            }
            else
            {
                Api.World.Logger.Warning("Текстура не найдена по пути: {0}", texturePath);
            }

            return textureAtlasPosition;
        }

        public Size2i AtlasSize => _capi.BlockTextureAtlas.Size;

        public void UpdateMesh(int slotid)
        {
            if (Api == null || Api.Side == EnumAppSide.Server || _capi == null)
                return;

            if (slotid >= this.inventory.Count)
                return;

            if (slotid != 0) // Показываем mesh только для входного слота (для визуализации формы)
            {
                _meshes[slotid] = null;
                return;
            }

            if (this.inventory[slotid].Empty)
            {
                _meshes[slotid] = null;
                return;
            }

            var stack = this.inventory[slotid].Itemstack;

            if (stack == null || stack.Collectible == null)
            {
                _meshes[slotid] = null;
                return;
            }

            var meshData = GenMesh(inventory[slotid]);
            _meshes[slotid] = meshData == null ? null : BuildShaftPile(meshData, stack);
        }

        // Верх цилиндров GrinderGearAxis* в покое, north, в блоках.
        private const float ShaftTopY = 1.48f;
        private const float ShaftCenterX = 1.26f;
        private static readonly float[] ShaftZ = { -0.40f, -0.15f, 0.10f, 0.35f };

        // Те же 12 точек, что у наземного хранилища для самородков (messy12Position).
        private static readonly float[] MessyX = { 0.6875f, 0.33f, 0.375f, 0.625f, 0.875f, 0.125f, 0.5f, 0.4375f, 0.8125f, 0.125f, 0.125f, 0.75f };
        private static readonly float[] MessyZ = { 0.4375f, 0.625f, 0.375f, 0.6875f, 0.5625f, 0.4375f, 0.1875f, 0.8125f, 0.125f, 0.8125f, 0.1875f, 0.875f };
        private const float BedX0 = 0.88f;
        private const float BedX1 = 1.68f;
        private const float BedZ0 = -0.46f;
        private const float BedZ1 = 0.42f;

        // Ступицы GearAxis2 и GearAxis3. Крошка с кончика зуба, радиус ~0.34.
        private const float GearRadius = 0.34f;
        private static readonly float[] LowerGearX = { 1.191f, 1.191f };
        private static readonly float[] LowerGearY = { 0.906f, 1.063f };
        private static readonly float[] LowerGearZ = { 0.425f, 0.425f };
        private static readonly float[] LowerGearSpin = { -1f, 1f };

        /// <summary>
        /// Куча на валах: те же места и случайный поворот, что у самородков на земле.
        /// </summary>
        private MeshData BuildShaftPile(MeshData proto, ItemStack stack)
        {
            var shown = Math.Clamp(stack.StackSize, 1, MessyX.Length);
            var layFlat = stack.Class == EnumItemClass.Item;
            var origin = new Vec3f(0.5f, 0f, 0.5f);
            var rnd = new Random(0);
            MeshData? pile = null;

            for (var i = 0; i < shown; i++)
            {
                var piece = proto.Clone();
                var yawTurns = (float)rnd.NextDouble();
                var scaleJitter = 0.9f + (float)rnd.NextDouble() * 0.2f;
                var tiltX = ((float)rnd.NextDouble() * 2f - 1f) * 28f;
                var tiltZ = ((float)rnd.NextDouble() * 2f - 1f) * 28f;

                var x = BedX0 + MessyX[i] * (BedX1 - BedX0);
                var z = BedZ0 + MessyZ[i] * (BedZ1 - BedZ0);
                var y = ShaftTopY + (i >= 6 ? 0.045f : (i % 3) * 0.012f);

                var scale = (layFlat ? 0.32f : 0.48f) * scaleJitter;
                piece.Scale(origin, scale, scale, scale);
                if (layFlat)
                    piece.Rotate(origin, 0f, 0f, 90f * GameMath.DEG2RAD);

                piece.Rotate(origin, tiltX * GameMath.DEG2RAD, yawTurns * GameMath.TWOPI, tiltZ * GameMath.DEG2RAD);
                piece.Translate(x - 0.5f, y, z - 0.5f);

                if (pile == null)
                    pile = piece;
                else
                    pile.AddMeshData(piece);
            }

            pile!.Rotate(new Vec3f(0.5f, 0.5f, 0.5f), 0f, GetRotation() * GameMath.DEG2RAD, 0f);
            return pile;
        }

        public MeshData? GenMesh(ItemSlot slot)
        {
            var stack = slot.Itemstack;
            if (stack == null)
                return null;

            MeshData meshData;
            try
            {
                var meshSource = stack.Collectible as IContainedMeshSource;

                if (meshSource != null)
                {
                    meshData = meshSource.GenMesh(slot, _capi.BlockTextureAtlas, Pos);
                    meshData.Rotate(new Vec3f(0.5f, 0.5f, 0.5f), 0f, Block.Shape.rotateY * 0.0174532924f, 0f);
                }
                else
                {
                    if (stack.Class == EnumItemClass.Block)
                    {
                        meshData = _capi.TesselatorManager.GetDefaultBlockMesh(stack.Block).Clone();
                    }
                    else
                    {
                        _nowTesselatingObj = stack.Collectible;
                        _nowTesselatingShape = null;

                        if (stack.Item.Shape != null)
                            _nowTesselatingShape = _capi.TesselatorManager.GetCachedShape(stack.Item.Shape.Base);

                        _capi.Tesselator.TesselateItem(stack.Item, out meshData, this);
                        meshData.RenderPassesAndExtraBits.Fill((short)2);
                    }
                }
            }
            catch (Exception e)
            {
                Api.World.Logger.Error("Не удалось выполнить тесселяцию предмета {0}: {1}", stack.Item.Code, e.Message);
                meshData = null;
            }

            return meshData;
        }

        private string? _inventoryVisualKey;

        public void UpdateMeshes()
        {
            for (var i = 0; i < this.inventory.Count; i++)
                UpdateMesh(i);

            // Размер кучи на валах зависит от количества, не только от кода предмета.
            var visual = InventoryVisual.Key(inventory) + "#" + (inventory[0].Itemstack?.StackSize ?? 0);
            if (_inventoryVisualKey != visual)
            {
                _inventoryVisualKey = visual;
                MarkDirty(true);
            }
        }

        #region Логика рецептов

        public static bool FindMatchingRecipe(ref CrusherRecipe currentRecipe, ref string currentRecipeName, InventoryCrusher inventory)
        {
            currentRecipe = null;
            currentRecipeName = string.Empty;

            foreach (var recipe in ElectricalProgressiveRecipeManager.CrusherRecipes)
            {
                if (MatchesRecipe(recipe, inventory))
                {
                    currentRecipe = recipe;
                    if (recipe.Outputs.Length > 0 && recipe.Outputs[0].ResolvedItemstack != null)
                    {
                        currentRecipeName = recipe.Outputs[0].ResolvedItemstack.GetName();
                    }
                    return true;
                }
            }

            return false;
        }

        private static bool MatchesRecipe(CrusherRecipe recipe, InventoryCrusher inventory)
        {
            var inputSlot = inventory[0];
            
            if (inputSlot.Empty) return false;
            
            if (recipe.Ingredients.Length > 0)
            {
                var ingred = recipe.Ingredients[0];
                if (ingred.Quantity > 0)
                {
                    if (!ingred.SatisfiesAsIngredient(inputSlot.Itemstack) ||
                        inputSlot.Itemstack.StackSize < ingred.Quantity)
                        return false;
                }
                else if (ingred.Quantity == 0)
                {
                    if (!ingred.SatisfiesAsIngredient(inputSlot.Itemstack))
                        return false;
                }
            }
            
            return true;
        }

        private bool HasRequiredItems()
        {
            if (CurrentRecipe == null) return false;

            if (CurrentRecipe.Ingredients.Length > 0)
            {
                var ingred = CurrentRecipe.Ingredients[0];
                var slot = InputSlot;

                if (ingred.Quantity == 0)
                {
                    if (slot.Empty || !ingred.SatisfiesAsIngredient(slot.Itemstack))
                        return false;
                }
                else if (ingred.Quantity > 0)
                {
                    if (slot.Empty || !ingred.SatisfiesAsIngredient(slot.Itemstack) ||
                        slot.Itemstack.StackSize < ingred.Quantity)
                        return false;
                }
            }

            return true;
        }

        private void ProcessCompletedCraft()
        {
            if (CurrentRecipe == null || Api == null || CurrentRecipe.Outputs == null || CurrentRecipe.Outputs.Length == 0)
                return;

            try
            {
                // Список из одних шансов тоже всегда кладёт один выход в основной слот.
                if (CurrentRecipe.PickWeighted || !HasGuaranteedOutput(CurrentRecipe))
                {
                    GiveWeightedOutput();
                }
                else
                {
                    var mainOutput = CurrentRecipe.Outputs[0];
                    if (Api.World.Rand.NextDouble() <= mainOutput.Chance)
                    {
                        var outputItem = mainOutput.ResolvedItemstack?.Clone();
                        if (outputItem != null)
                            TryMergeOrSpawn(outputItem, OutputSlotMain);
                    }

                    if (CurrentRecipe.Outputs.Length > 1)
                    {
                        var bonusOutput = CurrentRecipe.Outputs[1];
                        if (Api.World.Rand.NextDouble() <= bonusOutput.Chance)
                        {
                            var bonusItem = bonusOutput.ResolvedItemstack?.Clone();
                            if (bonusItem != null)
                                TryMergeOrSpawn(bonusItem, OutputSlotBonus);
                        }
                    }

                    for (int i = 2; i < CurrentRecipe.Outputs.Length; i++)
                    {
                        var output = CurrentRecipe.Outputs[i];
                        if (Api.World.Rand.NextDouble() <= output.Chance)
                        {
                            var outputItem = output.ResolvedItemstack?.Clone();
                            if (outputItem != null)
                                Api.World.SpawnItemEntity(outputItem, Pos.ToVec3d().Add(0.5, 0.5, 0.5));
                        }
                    }
                }

                // Расход ингредиентов
                if (CurrentRecipe.Ingredients.Length > 0)
                {
                    var ingred = CurrentRecipe.Ingredients[0];
                    if (ingred.Quantity > 0)
                    {
                        InputSlot.TakeOut(ingred.Quantity);
                        InputSlot.MarkDirty();
                    }
                }

                // Проверяем, можно ли продолжить с тем же рецептом
                if (HasRequiredItems() && CurrentRecipe != null)
                {
                    if (!FindMatchingRecipe(ref CurrentRecipe, ref CurrentRecipeName, inventory))
                    {
                        CurrentRecipe = null;
                        AccumulatedEnergy = 0;
                        RecipeProgress = 0;
                    }
                }
                else
                {
                    CurrentRecipe = null;
                    RecipeProgress = 0;
                }
            }
            catch (Exception ex)
            {
                Api.Logger.Error($"Crafting error in ECrusher at {Pos}: {ex}");
            }
        }

        private static bool HasGuaranteedOutput(CrusherRecipe recipe)
        {
            foreach (var output in recipe.Outputs)
            {
                if (output is { Chance: >= 1f, ResolvedItemstack: not null })
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Один выход из списка. Разные металлы занимают основной слот, затем бонусный.
        /// </summary>
        private void GiveWeightedOutput()
        {
            double total = 0;
            foreach (var output in CurrentRecipe.Outputs)
            {
                if (output?.ResolvedItemstack != null && output.Chance > 0)
                    total += output.Chance;
            }

            if (total <= 0)
                return;

            var roll = Api.World.Rand.NextDouble() * total;
            double cursor = 0;
            RecipeOutput chosen = null!;
            foreach (var output in CurrentRecipe.Outputs)
            {
                if (output?.ResolvedItemstack == null || output.Chance <= 0)
                    continue;

                chosen = output;
                cursor += output.Chance;
                if (roll < cursor)
                    break;
            }

            if (chosen?.ResolvedItemstack == null)
                return;

            var stack = chosen.ResolvedItemstack.Clone();
            if (OutputSlotMain.Empty || OutputSlotMain.Itemstack.Equals(Api.World, stack, GlobalConstants.IgnoredStackAttributes))
                TryMergeOrSpawn(stack, OutputSlotMain);
            else
                TryMergeOrSpawn(stack, OutputSlotBonus);
        }

        private void TryMergeOrSpawn(ItemStack stack, ItemSlot targetSlot)
        {
            if (targetSlot.Empty)
            {
                targetSlot.Itemstack = stack;
            }
            else if (targetSlot.Itemstack.Collectible == stack.Collectible &&
                    targetSlot.Itemstack.StackSize < targetSlot.Itemstack.Collectible.MaxStackSize)
            {
                var freeSpace = targetSlot.Itemstack.Collectible.MaxStackSize - targetSlot.Itemstack.StackSize;
                var toAdd = Math.Min(freeSpace, stack.StackSize);

                targetSlot.Itemstack.StackSize += toAdd;
                stack.StackSize -= toAdd;

                if (stack.StackSize > 0)
                {
                    Api.World.SpawnItemEntity(stack, Pos.ToVec3d().Add(0.5, 0.5, 0.5));
                }
            }
            else
            {
                Api.World.SpawnItemEntity(stack, Pos.ToVec3d().Add(0.5, 0.5, 0.5));
            }
            targetSlot.MarkDirty();
        }

        #endregion

        #region Основной цикл работы

        private void Every1000Ms(float dt)
        {
            var beh = GetBehavior<BEBehaviorECrusher>();
            if (beh == null)
            {
                StopAnimation();
                return;
            }

            var hasPower = beh.PowerSetting >= _maxConsumption * 0.1f;
            var hasRecipe = !InputSlot.Empty && FindMatchingRecipe(ref CurrentRecipe, ref CurrentRecipeName, inventory);
            var isCraftingNow = hasPower && hasRecipe && CurrentRecipe != null;

            if (isCraftingNow)
            {
                if (!_wasCraftingLastTick)
                {
                    StartAnimation();
                }

                // Обновляем прогресс из накопленной энергии
                if (CurrentRecipe != null && CurrentRecipe.EnergyOperation > 0)
                {
                    RecipeProgress = AccumulatedEnergy / (float)CurrentRecipe.EnergyOperation;
                    UpdateState(RecipeProgress);
                }
            }
            else if (_wasCraftingLastTick)
            {
                StopAnimation();
                MarkDirty(true);
            }

            _wasCraftingLastTick = isCraftingNow;
        }

        protected virtual void UpdateState(float progress)
        {
            if (Api?.Side == EnumAppSide.Client && _clientDialog?.IsOpened() == true)
                _clientDialog.Update(progress);

            MarkDirty();
        }

        #endregion

        #region Визуальные эффекты

        /// <summary>
        /// Пыль и крошка с валов, пока идёт переработка.
        /// </summary>
        private void CrushFxTick(float dt)
        {
            if (Api?.Side != EnumAppSide.Client || !StructureComplete || !_wasCraftingLastTick)
                return;

            var stack = InputSlot?.Itemstack;
            if (stack?.Collectible == null || InputSlot.Empty)
                return;

            for (var i = 0; i < ShaftZ.Length; i++)
            {
                SpawnCrushGrit(
                    stack,
                    ShaftCenterX - 0.32f, ShaftTopY, ShaftZ[i] - 0.05f,
                    ShaftCenterX + 0.32f, ShaftTopY + 0.08f, ShaftZ[i] + 0.05f,
                    2, 4);
            }

            SpawnCrushDust(
                stack,
                ShaftCenterX - 0.36f, ShaftTopY + 0.02f, ShaftZ[0] - 0.04f,
                ShaftCenterX + 0.36f, ShaftTopY + 0.16f, ShaftZ[ShaftZ.Length - 1] + 0.04f,
                2, 4);

            for (var i = 0; i < LowerGearX.Length; i++)
                SpawnGearSwirl(stack, LowerGearX[i], LowerGearY[i], LowerGearZ[i], LowerGearSpin[i]);
        }

        /// <summary>
        /// То же облако, что над валами, с обода шестерни.
        /// </summary>
        private void SpawnGearSwirl(ItemStack stack, float cx, float cy, float cz, float spinSign)
        {
            const int count = 3;
            float phase = (Api.World.ElapsedMilliseconds % 2500) / 2500f * GameMath.TWOPI;

            for (var k = 0; k < count; k++)
            {
                float ang = phase * spinSign + k * (GameMath.TWOPI / count);
                float rad = GearRadius + ((k % 5) - 2) * 0.012f;
                float lx = cx + GameMath.Cos(ang) * rad;
                float lz = cz + GameMath.Sin(ang) * rad;
                float ly = cy + ((k % 3) - 1) * 0.012f;

                SpawnCrushDust(
                    stack,
                    lx - 0.04f, ly, lz - 0.04f,
                    lx + 0.04f, ly + 0.08f, lz + 0.04f,
                    1, 1);
            }
        }

        private void SpawnCrushDust(ItemStack stack, float x0, float y0, float z0, float x1, float y1, float z1, int minQty, int maxQty)
        {
            GetWorldSpawnBox(x0, y0, z0, x1, y1, z1, out var dustMin, out var dustSize);
            var dust = new SimpleParticleProperties(
                minQuantity: minQty,
                maxQuantity: maxQty,
                color: ColorUtil.WhiteArgb,
                minPos: dustMin,
                maxPos: dustMin.AddCopy(dustSize.X, dustSize.Y, dustSize.Z),
                minVelocity: new Vec3f(-0.2f, 0.08f, -0.2f),
                maxVelocity: new Vec3f(0.2f, 0.4f, 0.2f),
                lifeLength: 0.7f,
                gravityEffect: 0.12f,
                minSize: 0.16f,
                maxSize: 0.36f,
                model: EnumParticleModel.Quad
            );
            dust.AddPos = dustSize;
            dust.OpacityEvolve = new EvolvingNatFloat(EnumTransformFunction.LINEAR, -180f);
            dust.SizeEvolve = new EvolvingNatFloat(EnumTransformFunction.LINEAR, 0.35f);
            dust.WindAffected = false;
            dust.WithTerrainCollision = false;
            ApplyStackColor(dust, stack);
            Api.World.SpawnParticles(dust);
        }

        private void SpawnCrushGrit(ItemStack stack, float x0, float y0, float z0, float x1, float y1, float z1, int minQty, int maxQty)
        {
            GetWorldSpawnBox(x0, y0, z0, x1, y1, z1, out var gritMin, out var gritSize);
            var grit = new SimpleParticleProperties(
                minQuantity: minQty,
                maxQuantity: maxQty,
                color: ColorUtil.WhiteArgb,
                minPos: gritMin,
                maxPos: gritMin.AddCopy(gritSize.X, gritSize.Y, gritSize.Z),
                minVelocity: new Vec3f(-0.55f, 0.2f, -0.55f),
                maxVelocity: new Vec3f(0.55f, 1.05f, 0.55f),
                lifeLength: 0.45f,
                gravityEffect: 0.8f,
                minSize: 0.03f,
                maxSize: 0.07f,
                model: EnumParticleModel.Cube
            );
            grit.AddPos = gritSize;
            grit.WindAffected = false;
            grit.WithTerrainCollision = false;
            ApplyStackColor(grit, stack);
            Api.World.SpawnParticles(grit);
        }

        private void GetWorldSpawnBox(
            float x0, float y0, float z0,
            float x1, float y1, float z1,
            out Vec3d worldMin,
            out Vec3d size)
        {
            var a = GetRotatedOffset(x0, y0, z0);
            var b = GetRotatedOffset(x1, y1, z1);
            double minX = Math.Min(a.X, b.X);
            double minY = Math.Min(a.Y, b.Y);
            double minZ = Math.Min(a.Z, b.Z);
            double maxX = Math.Max(a.X, b.X);
            double maxY = Math.Max(a.Y, b.Y);
            double maxZ = Math.Max(a.Z, b.Z);
            worldMin = Pos.ToVec3d().Add(minX, minY, minZ);
            size = new Vec3d(maxX - minX, maxY - minY, maxZ - minZ);
        }

        private static void ApplyStackColor(SimpleParticleProperties props, ItemStack stack)
        {
            if (stack.Class == EnumItemClass.Item)
                props.ColorByItem = stack.Item;
            else if (stack.Block != null)
                props.ColorByBlock = stack.Block;
        }

        /// <summary>
        /// Локальная точка north вокруг центра блока, тем же yaw, что у аниматора валов.
        /// </summary>
        private Vec3d GetRotatedOffset(float lx, float ly, float lz)
        {
            float ox = lx - 0.5f;
            float oz = lz - 0.5f;
            float deg = GetRotation();
            if (deg == 0)
                return new Vec3d(lx, ly, lz);

            float rad = deg * GameMath.DEG2RAD;
            float cos = GameMath.Cos(rad);
            float sin = GameMath.Sin(rad);
            float rx = ox * cos + oz * sin;
            float rz = -ox * sin + oz * cos;
            return new Vec3d(0.5f + rx, ly, 0.5f + rz);
        }

        private void StartAnimation()
        {
            if (Api?.Side != EnumAppSide.Client || CurrentRecipe == null)
                return;

            EnsureAnimatorReady();
            if (AnimUtil == null) return;

            var beh = GetBehavior<BEBehaviorECrusher>();
            if (beh == null) return;

            if (AnimUtil?.activeAnimationsByAnimCode.ContainsKey("work-on") == false)
            {
                AnimUtil.StartAnimation(new AnimationMetaData()
                {
                    Animation = "work-on",
                    Code = "work-on",
                    AnimationSpeed = 1F,
                    EaseOutSpeed = 2.0f,
                    EaseInSpeed = 1f
                });
            }
        }

        private void StopAnimation()
        {
            if (Api?.Side != EnumAppSide.Client || AnimUtil == null)
                return;

            if (AnimUtil?.activeAnimationsByAnimCode.ContainsKey("work-on") == true)
            {
                AnimUtil.StopAnimation("work-on");
            }
        }
        
        private void CheckAnimationFrame(float dt)
        {
            if (Api?.Side != EnumAppSide.Client || AnimUtil == null!)
                return;

            const int startFrame = 280;
            if (AnimUtil.activeAnimationsByAnimCode.ContainsKey("work-on"))
            {
                var currentTime = Api.World.ElapsedMilliseconds;
                _lastAnimationCheckTime = currentTime;

                var currentFrame = AnimUtil.animator.Animations[0].CurrentFrame;
                if (currentFrame >= startFrame && _lastSoundFrame != startFrame)
                {
                    PlayCrusherSound();
                    _lastSoundFrame = startFrame;
                }
                else if ((int)currentFrame < startFrame)
                {
                    _lastSoundFrame = -1;
                }
            }
            else
            {
                _lastSoundFrame = -1;
            }
        }

        private void PlayCrusherSound()
        {
            if (Api?.Side != EnumAppSide.Client)
                return;

            var capi = Api as ICoreClientAPI;
            capi.World.PlaySoundAt(
                _soundCrusher,
                Pos.X + 0.5, Pos.Y + 0.5, Pos.Z + 0.5,
                null,
                false,
                32,
                1f
            );
        }

        #endregion

        #region GUI и взаимодействие

        public override bool OnPlayerRightClick(IPlayer byPlayer, BlockSelection blockSel)
        {
            if (!StructureComplete)
                return true;

            if (Api.Side == EnumAppSide.Client)
            {
                toggleInventoryDialogClient(byPlayer, () =>
                {
                    _clientDialog = new GuiDialogCrusher(DialogTitle, Inventory, Pos, _capi);
                    _clientDialog.Update(RecipeProgress);
                    return _clientDialog;
                });
            }
            return true;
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

            if (packetid != 1001)
                return;
            (this.Api.World as IClientWorldAccessor).Player.InventoryManager.CloseInventory((IInventory)this.Inventory);
            this.invDialog?.TryClose();
            this.invDialog?.Dispose();
            this.invDialog = (GuiDialogBlockEntity)null!;
        }

        #endregion

        #region Сохранение состояния

        public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor worldForResolving)
        {
            base.FromTreeAttributes(tree, worldForResolving);
            Inventory.FromTreeAttributes(tree.GetTreeAttribute("_inventory"));
            RecipeProgress = tree.GetFloat("PowerCurrent");
            AccumulatedEnergy = tree.GetInt("accumulatedEnergy");

            if (Api != null)
                Inventory.AfterBlocksLoaded(Api.World);

            if (Api is ICoreClientAPI)
            {
                UpdateMeshes();
                EnsureAnimatorReady();
            }

            if (Api?.Side == EnumAppSide.Client && _clientDialog != null)
                _clientDialog.Update(RecipeProgress);
        }

        public override void ToTreeAttributes(ITreeAttribute tree)
        {
            base.ToTreeAttributes(tree);
            ITreeAttribute invTree = new TreeAttribute();
            Inventory.ToTreeAttributes(invTree);
            tree["_inventory"] = invTree;
            tree.SetFloat("PowerCurrent", RecipeProgress);
            tree.SetInt("accumulatedEnergy", AccumulatedEnergy);
            tree.SetBool("structureComplete", StructureComplete);
        }

        #endregion

        #region Жизненный цикл

        public override void OnBlockPlaced(ItemStack? byItemStack = null)
        {
            base.OnBlockPlaced(byItemStack);

            if (ElectricalProgressive == null! || byItemStack == null)
                return;

            LoadEProperties.Load(this.Block, this);
        }

        public override bool OnTesselation(ITerrainMeshPool mesher, ITesselatorAPI tesselator)
        {
            // Incomplete: только blueprint — иначе return false дорисует обычный incomplete shape
            var construct = GetBehavior<MachineConstruct>();
            if (construct is { IsRenderingBlueprint: true })
                return base.OnTesselation(mesher, tesselator);

            // MachineConstruct (Core) рисует stage-mesh сам через BEBehavior.OnTesselation
            if (IsFormed)
                EnsureAnimatorReady();

            base.OnTesselation(mesher, tesselator);

            if (_meshes != null!)
            {
                for (var i = 0; i < _meshes.Length; i++)
                {
                    if (_meshes[i] != null)
                        mesher.AddMeshData(_meshes[i]);
                }
            }

            if (AnimUtil?.activeAnimationsByAnimCode.ContainsKey("work-on") == false)
            {
                return false;
            }

            return true;
        }

        public override void OnBlockRemoved()
        {
            base.OnBlockRemoved();

            if (ElectricalProgressive != null!)
            {
                ElectricalProgressive.Connection = Facing.None;
            }

            if (this.Api is ICoreClientAPI && this._clientDialog != null!)
            {
                this._clientDialog?.TryClose();
                this._clientDialog = null;
            }

            StopAnimation();

            if (this.Api.Side == EnumAppSide.Client && this.AnimUtil != null!)
            {
                this.AnimUtil?.Dispose();
            }

            _mesh?.Dispose();
            _resultingShape = null;

            _meshes = null!;
            _nowTesselatingShape = null!;
            _nowTesselatingObj = null!;
        }

        public override void OnBlockUnloaded()
        {
            base.OnBlockUnloaded();
            this._clientDialog?.TryClose();

            _mesh?.Dispose();
            _resultingShape = null;

            _meshes = null!;
            _nowTesselatingShape = null!;
            _nowTesselatingObj = null!;
            _capi = null!;
        }

        #endregion
    }
}