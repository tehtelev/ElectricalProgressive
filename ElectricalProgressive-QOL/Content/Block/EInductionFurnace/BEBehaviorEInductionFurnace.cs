using ElectricalProgressive.Interface;
using ElectricalProgressive.Utils;
using System.Text;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;

namespace ElectricalProgressive.Content.Block.EInductionFurnace;

public class BEBehaviorEInductionFurnace : BlockEntityBehavior, IElectricConsumer
{
    public const string PowerSettingKey = "electricalprogressive:powersetting";

    readonly int _maxConsumption;
    bool _hasBurnout;
    bool _prepareBurnout;

    public int PowerSetting { get; set; }
    public float AvgConsumeCoeff { get; set; }

    public BEBehaviorEInductionFurnace(BlockEntity blockEntity) : base(blockEntity)
    {
        _maxConsumption = MyMiniLib.GetAttributeInt(Block, "maxConsumption", 400);
    }

    BlockEntityEInductionFurnace? Furnace => Blockentity as BlockEntityEInductionFurnace;

    bool Burned => Block.Variant["state"] == "burned";

    public bool Working => Furnace?.CanHeat() == true;

    public override void GetBlockInfo(IPlayer forPlayer, StringBuilder stringBuilder)
    {
        base.GetBlockInfo(forPlayer, stringBuilder);

        // Пока конструкция не собрана, потребление и температура не показываем
        if (Furnace == null || Burned || !Furnace.IsAssembled)
            return;

        stringBuilder.AppendLine(StringHelper.Progressbar(PowerSetting * 100f / _maxConsumption));
        stringBuilder.AppendLine("├ " + Lang.Get("electricalprogressivebasics:Consumption") + ": " + PowerSetting + "/" + _maxConsumption + " " + Lang.Get("electricalprogressivebasics:W"));
        stringBuilder.AppendLine("└ " + Lang.Get("Temperature") + ": " + (int)Furnace.FurnaceTemperature + "°");
        stringBuilder.AppendLine();
    }

    public float Consume_request()
    {
        if (Furnace?.CanHeat() == true)
            return _maxConsumption;

        return PowerSetting = 0;
    }

    public void Consume_receive(float amount)
    {
        if (!Working)
            amount = 0;

        if (PowerSetting != (int)amount)
            PowerSetting = (int)amount;
    }

    public float getPowerReceive()
    {
        return PowerSetting;
    }

    public float getPowerRequest()
    {
        return Consume_request();
    }

    public void Update()
    {
        var entity = Furnace;
        if (entity?.ElectricalProgressive?.AllEparams == null)
            return;

        var anyBurnout = false;
        var anyPrepare = false;

        foreach (var eParam in entity.ElectricalProgressive.AllEparams)
        {
            if (eParam.burnout)
                anyBurnout = true;

            if (eParam.ticksBeforeBurnout > 0)
                anyPrepare = true;
        }

        if (anyBurnout != _hasBurnout || anyPrepare != _prepareBurnout)
        {
            _hasBurnout = anyBurnout;
            _prepareBurnout = anyPrepare;
            entity.MarkDirty(true);
        }

        if (!_hasBurnout || Burned)
            return;

        var side = entity.Block.Variant["side"];
        var burnedBlock = Api.World.GetBlock(Block.CodeWithVariants(
            ["state", "side"],
            ["burned", side]));

        if (burnedBlock == null)
            return;

        Api.World.BlockAccessor.ExchangeBlock(burnedBlock.BlockId, Pos);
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
