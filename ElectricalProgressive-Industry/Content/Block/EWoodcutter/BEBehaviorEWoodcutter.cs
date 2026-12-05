using ElectricalProgressive.Interface;
using ElectricalProgressive.Utils;
using System;
using System.Linq;
using System.Text;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;

namespace ElectricalProgressive.Content.Block.EWoodcutter;

public class BEBehaviorEWoodcutter : BlockEntityBehavior, IElectricConsumer
{
    public const string PowerSettingKey = "electricalprogressive:powersetting";

    public int PowerSetting { get; set; }

    /// <summary>
    /// Максимальное потребление
    /// </summary>
    private readonly int _maxConsumption;

    private readonly BlockEntityEWoodcutter _entityEWoodcutter;

    public bool IsBurned => this.Block.Code.GetName().Contains("burned"); // пока так 
    public float AvgConsumeCoeff { get; set; }

    public BEBehaviorEWoodcutter(BlockEntity blockentity) : base(blockentity)
    {

        _maxConsumption = MyMiniLib.GetAttributeInt(Block, "maxConsumption", 100);
        _entityEWoodcutter = blockentity as BlockEntityEWoodcutter;

    }

    private const float IdleWatts = 20f;
    private const float WorkWatts = 100f;

    private float CalculateRequest()
    {
        if (IsBurned || _entityEWoodcutter is null)
            return 0f;

        return _entityEWoodcutter.Stage is
            BlockEntityEWoodcutter.WoodcutterStage.PlantTree or
            BlockEntityEWoodcutter.WoodcutterStage.ChopTree
            ? WorkWatts
            : IdleWatts;
    }

    public float Consume_request()
    {
        return CalculateRequest();
    }

    public void Consume_receive(float amount)
    {
        var request = CalculateRequest();

        // Частичной мощности хватает: пила замедляется, но не бросает дерево.
        // Встаёт только когда ватт нет совсем.
        var newValue = request > 0f && amount < 1f;
        if (newValue != _entityEWoodcutter.IsNotEnoughEnergy)
        {
            _entityEWoodcutter.IsNotEnoughEnergy = newValue;
            _entityEWoodcutter.MarkDirty();
        }

        var watts = (int)amount;
        if (watts != PowerSetting)
        {
            PowerSetting = watts;
            Blockentity.MarkDirty();
        }
    }

    public float getPowerReceive()
    {
        return PowerSetting;
    }

    public float getPowerRequest()
    {
        var request = CalculateRequest();
        return Math.Clamp(request, 0, _maxConsumption);
    }

    public void Update()
    {
        //смотрим надо ли обновить модельку когда сгорает прибор
        if (Blockentity is not BlockEntityEWoodcutter entity ||
            entity.ElectricalProgressive == null ||
            entity.ElectricalProgressive.AllEparams is null)
        {
            return;
        }

        var hasBurnout = entity.ElectricalProgressive.AllEparams.Any(e => e.burnout);
        //if (hasBurnout)
        //    ParticleManager.SpawnBlackSmoke(Api.World, Pos.ToVec3d().Add(0.5, 0.5, 0.5));

        if (!hasBurnout || entity.Block.Variant["state"] == "burned")
            return;

        var side = entity.Block.Variant["side"];

        string[] types = ["state", "side"];
        string[] variants = ["burned", side];

        Api.World.BlockAccessor.ExchangeBlock(Api.World.GetBlock(Block.CodeWithVariants(types, variants)).BlockId, Pos);
    }

    public override void GetBlockInfo(IPlayer forPlayer, StringBuilder stringBuilder)
    {
        base.GetBlockInfo(forPlayer, stringBuilder);

        //проверяем не сгорел ли прибор
        if (Api.World.BlockAccessor.GetBlockEntity(Blockentity.Pos) is BlockEntityEWoodcutter entity)
        {
            var voltage = MyMiniLib.GetAttributeInt(Block, "voltage", 32);
            stringBuilder.AppendLine(Lang.Get("electricalprogressivebasics:Voltage") + ": " + voltage + " " + Lang.Get("electricalprogressivebasics:V"));

            if (IsBurned)
            {
                stringBuilder.AppendLine(Lang.Get("Burned"));
            }
            else
            {
                stringBuilder.AppendLine(StringHelper.Progressbar(PowerSetting * 100.0f / _maxConsumption));
                stringBuilder.AppendLine("└ " + Lang.Get("electricalprogressivebasics:Consumption") + ": " + PowerSetting + "/" + _maxConsumption + " " + Lang.Get("electricalprogressivebasics:W"));
            }
        }

        stringBuilder.AppendLine();
    }

    public override void ToTreeAttributes(ITreeAttribute tree)
    {
        base.ToTreeAttributes(tree);
        tree.SetInt(PowerSettingKey, PowerSetting);
    }

    public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor worldAccessForResolve)
    {
        base.FromTreeAttributes(tree, worldAccessForResolve);
        PowerSetting = tree.GetInt(PowerSettingKey);
    }
}