using Cairo;
using System;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace ElectricalProgressive.Content.Block.EDistiller;

public class GuiDialogEDistiller : GuiDialogBlockEntity
{
    private readonly ICoreClientAPI _capi;
    private readonly BlockEntityEDistiller _be;
    private long _lastRedrawMs;
    private long _lastTextMs;
    private ElementBounds _mashBounds;
    private ElementBounds _waterBounds;
    private ElementBounds _productBounds;

    public GuiDialogEDistiller(
        string dialogTitle,
        InventoryBase inventory,
        BlockPos pos,
        ICoreClientAPI capi,
        BlockEntityEDistiller be)
        : base(dialogTitle, inventory, pos, capi)
    {
        if (IsDuplicate)
            return;

        _capi = capi;
        _be = be;
        capi.World.Player.InventoryManager.OpenInventory(inventory);
        SetupDialog();
    }

    private static string T(string key) => Lang.Get("electricalprogressiveindustry:" + key);
    private static string T(string key, params object[] args) => Lang.Get("electricalprogressiveindustry:" + key, args);

    private void OnTitleBarClose() => TryClose();

    private void SetupDialog()
    {
        var top = GuiStyle.TitleBarHeight + 4;
        // Шкалы ближе. Подпись шире бака и стоит по его центру.
        _mashBounds = ElementBounds.Fixed(16, top, 44, 150);
        _waterBounds = ElementBounds.Fixed(100, top, 44, 150);
        _productBounds = ElementBounds.Fixed(198, top, 44, 150);
        var mashBounds = _mashBounds;
        var waterBounds = _waterBounds;
        var productBounds = _productBounds;
        var infoBg = ElementBounds.Fixed(272, top, 250, 174);
        var infoText = ElementBounds.Fixed(278, top + 4, 238, 166);

        var bg = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
        bg.BothSizing = ElementSizing.FitToChildren;
        bg.WithChildren(ElementBounds.Fixed(0, 0, 528, 228));

        var dialog = ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.RightMiddle)
            .WithFixedAlignmentOffset(-GuiStyle.DialogToScreenPadding, 0);

        var font = CairoFont.WhiteDetailText();
        var labelFont = CairoFont.WhiteDetailText().WithFontSize(12).WithOrientation(EnumTextOrientation.Center);

        ClearComposers();
        SingleComposer = _capi.Gui
            .CreateCompo("blockentityedistiller" + BlockEntityPosition, dialog)
            .AddShadedDialogBG(bg)
            .AddDialogTitleBar(DialogTitle, OnTitleBarClose)
            .BeginChildElements(bg)
            .AddInset(mashBounds.ForkBoundingParent(2, 2, 2, 2), 2)
            .AddDynamicCustomDraw(mashBounds, (ctx, s, b) => DrawTank(ctx, b, _be.MashSlot, _be.MashLitres, _be.MashCapacity), "mashDrawer")
            .AddDynamicText(LiquidCaption(_be.MashSlot), labelFont, ElementBounds.Fixed(2, top + 154, 74, 32), "mashName")
            .AddInset(waterBounds.ForkBoundingParent(2, 2, 2, 2), 2)
            .AddDynamicCustomDraw(waterBounds, (ctx, s, b) => DrawTank(ctx, b, _be.WaterSlot, _be.WaterLitres, _be.WaterCapacity), "waterDrawer")
            .AddDynamicText(LiquidCaption(_be.WaterSlot), labelFont, ElementBounds.Fixed(78, top + 154, 90, 32), "waterName")
            .AddInset(productBounds.ForkBoundingParent(2, 2, 2, 2), 2)
            .AddDynamicCustomDraw(productBounds, (ctx, s, b) => DrawTank(ctx, b, _be.ProductSlot, _be.ProductLitres, _be.ProductCapacity), "productDrawer")
            .AddDynamicText(LiquidCaption(_be.ProductSlot), labelFont, ElementBounds.Fixed(172, top + 154, 96, 32), "productName")
            .AddDynamicCustomDraw(infoBg, OnInfoBackground, "infoBg")
            .AddDynamicText(_be.GetGuiText(), font, infoText, "statusText")
            .EndChildElements()
            .Compose();

        _lastRedrawMs = _capi.ElapsedMilliseconds;
    }

    public override void OnMouseDown(MouseEvent args)
    {
        if (!args.Handled && TryTakeWithBucket(args))
        {
            args.Handled = true;
            return;
        }

        base.OnMouseDown(args);
    }

    private bool TryTakeWithBucket(MouseEvent args)
    {
        if (args.Button != EnumMouseButton.Left && args.Button != EnumMouseButton.Right)
            return false;

        var tank = HitTank(args.X, args.Y);
        if (tank < 0 || BlockEntityPosition == null)
            return false;

        var player = _capi.World.Player;
        var hand = player.InventoryManager.MouseItemSlot;
        if (!HoldsLiquidContainer(hand))
            hand = player.InventoryManager.ActiveHotbarSlot;
        if (!HoldsLiquidContainer(hand))
            return false;

        var onePortion = player.Entity.Controls.ShiftKey ? (byte)1 : (byte)0;
        _capi.Network.SendBlockEntityPacket(BlockEntityPosition, BlockEntityEDistiller.PacketTakeLiquid,
            new[] { (byte)tank, onePortion });
        return true;
    }

    private static bool HoldsLiquidContainer(ItemSlot slot)
    {
        var collectible = slot?.Itemstack?.Collectible;
        return collectible is ILiquidSink or ILiquidSource;
    }

    private int HitTank(int x, int y)
    {
        if (Inside(_mashBounds, x, y))
            return InventoryEDistiller.MashSlotId;
        if (Inside(_waterBounds, x, y))
            return InventoryEDistiller.WaterSlotId;
        if (Inside(_productBounds, x, y))
            return InventoryEDistiller.ProductSlotId;
        return -1;
    }

    private static bool Inside(ElementBounds bounds, int x, int y)
    {
        if (bounds == null)
            return false;
        return x >= bounds.absX && x <= bounds.absX + bounds.OuterWidth
            && y >= bounds.absY && y <= bounds.absY + bounds.OuterHeight;
    }

    public void Update()
    {
        if (!IsOpened() || SingleComposer == null)
            return;

        var now = _capi.ElapsedMilliseconds;
        if (now - _lastTextMs > 250)
        {
            SingleComposer.GetDynamicText("statusText")?.SetNewText(_be.GetGuiText());
            SingleComposer.GetDynamicText("mashName")?.SetNewText(LiquidCaption(_be.MashSlot));
            SingleComposer.GetDynamicText("waterName")?.SetNewText(LiquidCaption(_be.WaterSlot));
            SingleComposer.GetDynamicText("productName")?.SetNewText(LiquidCaption(_be.ProductSlot));
            _lastTextMs = now;
        }

        if (now - _lastRedrawMs > 400)
        {
            SingleComposer.GetCustomDraw("mashDrawer")?.Redraw();
            SingleComposer.GetCustomDraw("waterDrawer")?.Redraw();
            SingleComposer.GetCustomDraw("productDrawer")?.Redraw();
            _lastRedrawMs = now;
        }
    }

    private static string LiquidCaption(ItemSlot slot)
        => slot == null || slot.Empty ? T("edistiller-empty") : slot.Itemstack.GetName();

    private static void OnInfoBackground(Context ctx, ImageSurface surface, ElementBounds bounds)
    {
        ctx.SetSourceRGB(0.1, 0.1, 0.15);
        ctx.Rectangle(0, 0, bounds.InnerWidth, bounds.InnerHeight);
        ctx.Fill();
        ctx.SetSourceRGB(0.3, 0.3, 0.4);
        ctx.LineWidth = 1;
        ctx.Rectangle(0, 0, bounds.InnerWidth, bounds.InnerHeight);
        ctx.Stroke();
    }

    private void DrawTank(Context ctx, ElementBounds bounds, ItemSlot slot, float litres, float capacity)
    {
        var rel = capacity <= 0 ? 0 : GameMath.Clamp(litres / capacity, 0f, 1f);
        var top = (1.0 - rel) * bounds.InnerHeight;

        if (litres > 0)
        {
            ctx.Rectangle(0, top, bounds.InnerWidth, bounds.InnerHeight - top);
            var stack = slot?.Itemstack;
            var props = stack != null ? BlockLiquidContainerBase.GetContainableProps(stack) : null;
            if (props?.Texture != null)
            {
                ctx.Save();
                var m = ctx.Matrix;
                m.Scale(GuiElement.scaled(3.0), GuiElement.scaled(3.0));
                ctx.Matrix = m;
                var tex = props.Texture.Base.Clone().WithPathAppendixOnce(".png");
                GuiElement.fillWithPattern(_capi, ctx, tex, true, false, props.Texture.Alpha);
                ctx.Restore();
            }
            else
            {
                ctx.SetSourceRGB(0.25, 0.45, 0.8);
                ctx.Fill();
            }
        }

        ctx.SetSourceRGB(0, 0, 0);
        ctx.LineWidth = 2;
        ctx.Rectangle(0, 0, bounds.InnerWidth, bounds.InnerHeight);
        ctx.Stroke();

        ctx.SelectFontFace("sans-serif", FontSlant.Normal, FontWeight.Bold);
        ctx.SetFontSize(9);
        var label = litres <= 0 ? T("edistiller-empty") : T("edistiller-litres-short", litres.ToString("0.#"));
        var ext = ctx.TextExtents(label);
        ctx.SetSourceRGB(1, 1, 1);
        ctx.MoveTo(Math.Max(1, (bounds.InnerWidth - ext.Width) / 2), bounds.InnerHeight - 6);
        ctx.ShowText(label);
    }
}
