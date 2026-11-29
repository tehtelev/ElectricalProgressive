using Cairo;
using System;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

namespace ElectricalProgressive.Content.Block.EInductionFurnace;

public class GuiDialogEInductionFurnace : GuiDialogBlockEntity
{
    bool _haveCookingContainer;
    string? _currentOutputText;
    ElementBounds? _cookingBounds;
    double _arrowY;
    long _lastRedrawMs;
    EnumPosFlag _screenPos;

    public GuiDialogEInductionFurnace(string dialogTitle, InventoryBase inventory, BlockPos blockEntityPosition, SyncedTreeAttribute tree, ICoreClientAPI capi)
        : base(dialogTitle, inventory, blockEntityPosition, capi)
    {
        if (IsDuplicate)
            return;

        tree.OnModified.Add(new TreeModifiedListener { listener = OnAttributesModified });
        Attributes = tree;
    }

    void OnInventorySlotModified(int slotid)
    {
        SetupDialog();
    }

    void SetupDialog()
    {
        var hoveredSlot = capi.World.Player.InventoryManager.CurrentHoveredSlot;
        if (hoveredSlot != null && hoveredSlot.Inventory?.InventoryID != Inventory.InventoryID)
            hoveredSlot = null;

        var newOutputText = Attributes.GetString("outputText", "");
        var slotCount = Attributes.GetInt("quantityCookingSlots");
        if (slotCount > Inventory.Count - 3)
            slotCount = Math.Max(0, Inventory.Count - 3);

        var newHaveContainer = Attributes.GetInt("haveCookingContainer") > 0 && slotCount > 0;

        if (_haveCookingContainer == newHaveContainer && SingleComposer != null)
        {
            var outputTextElem = SingleComposer.GetDynamicText("outputText");
            outputTextElem.SetNewText(newOutputText, true);
            SingleComposer.GetCustomDraw("symbolDrawer")?.Redraw();
            _currentOutputText = newOutputText;
            return;
        }

        _haveCookingContainer = newHaveContainer;
        _currentOutputText = newOutputText;

        var dialogHeight = newHaveContainer ? 180 : 110;
        var contentBounds = ElementBounds.Fixed(0, 0, 210, dialogHeight);
        _cookingBounds = ElementStdBounds.SlotGrid(EnumDialogArea.None, 0, 36, 4, 1);
        var inputY = newHaveContainer ? _cookingBounds.fixedY + _cookingBounds.fixedHeight + 8 : 36;
        _arrowY = inputY + 2;

        var inputSlotBounds = ElementStdBounds.SlotGrid(EnumDialogArea.None, 0, inputY, 1, 1);
        var outputSlotBounds = ElementStdBounds.SlotGrid(EnumDialogArea.None, 153, inputY, 1, 1);

        var bgBounds = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
        bgBounds.BothSizing = ElementSizing.FitToChildren;
        bgBounds.WithChildren(contentBounds);

        var dialogBounds = ElementStdBounds.AutosizedMainDialog
            .WithFixedAlignmentOffset(IsRight(_screenPos) ? -GuiStyle.DialogToScreenPadding : GuiStyle.DialogToScreenPadding, 0)
            .WithAlignment(IsRight(_screenPos) ? EnumDialogArea.RightMiddle : EnumDialogArea.LeftMiddle);

        var cookingSlotIds = new int[slotCount];
        for (var i = 0; i < slotCount; i++)
            cookingSlotIds[i] = 3 + i;

        var composer = capi.Gui
            .CreateCompo("blockentityeindfurnace" + BlockEntityPosition, dialogBounds)
            .AddShadedDialogBG(bgBounds)
            .AddDialogTitleBar(DialogTitle, OnTitleBarClose)
            .BeginChildElements(bgBounds)
            .AddDynamicCustomDraw(contentBounds, OnBgDraw, "symbolDrawer")
            .AddDynamicText("", CairoFont.WhiteDetailText(), ElementBounds.Fixed(0, 0, 210, 32), "outputText");

        if (newHaveContainer)
            composer = composer.AddItemSlotGrid(Inventory, SendInvPacket, 4, cookingSlotIds, _cookingBounds, "ingredientSlots");

        SingleComposer = composer
            .AddItemSlotGrid(Inventory, SendInvPacket, 1, [1], inputSlotBounds, "crucibleslot")
            .AddDynamicText("", CairoFont.WhiteDetailText(), inputSlotBounds.RightCopy(17, 16).WithFixedSize(70, 30), "oretemp")
            .AddItemSlotGrid(Inventory, SendInvPacket, 1, [2], outputSlotBounds, "outputslot")
            .AddDynamicText("", CairoFont.WhiteDetailText(), ElementBounds.Fixed(0, inputY + 52, 120, 24), "furnacetemp")
            .EndChildElements()
            .Compose();

        _lastRedrawMs = capi.ElapsedMilliseconds;
        SingleComposer.GetDynamicText("outputText").SetNewText(_currentOutputText, true);

        if (hoveredSlot != null)
            SingleComposer.OnMouseMove(new MouseEvent(capi.Input.MouseX, capi.Input.MouseY));
    }

    void OnAttributesModified()
    {
        if (!IsOpened() || SingleComposer == null)
            return;

        var furnaceTemp = Attributes.GetFloat("furnaceTemperature");
        var chargeTemp = Attributes.GetFloat("chargeTemperature");
        SingleComposer.GetDynamicText("furnacetemp").SetNewText(TempText(furnaceTemp));
        SingleComposer.GetDynamicText("oretemp").SetNewText(TempText(chargeTemp));

        var have = Attributes.GetInt("haveCookingContainer") > 0;
        if (have != _haveCookingContainer)
        {
            SetupDialog();
            return;
        }

        SingleComposer.GetDynamicText("outputText").SetNewText(Attributes.GetString("outputText", ""), true);

        if (capi.ElapsedMilliseconds - _lastRedrawMs > 500)
        {
            SingleComposer.GetCustomDraw("symbolDrawer")?.Redraw();
            _lastRedrawMs = capi.ElapsedMilliseconds;
        }
    }

    static string TempText(float value)
    {
        if (value > 0 && value <= 20)
            return Lang.Get("Cold");

        var text = value.ToString("#");
        return text.Length > 0 ? text + "°C" : "";
    }

    void OnBgDraw(Context ctx, ImageSurface surface, ElementBounds currentBounds)
    {
        ctx.Save();
        var matrix = ctx.Matrix;
        matrix.Translate(GuiElement.scaled(63), GuiElement.scaled(_arrowY));
        matrix.Scale(GuiElement.scaled(0.6), GuiElement.scaled(0.6));
        ctx.Matrix = matrix;
        capi.Gui.Icons.DrawArrowRight(ctx, 2);

        var maxTime = Attributes.GetFloat("maxOreCookingTime", 1);
        if (maxTime < 1)
            maxTime = 1;

        var cookingRel = Attributes.GetFloat("oreCookingTime") / maxTime;
        if (cookingRel < 0)
            cookingRel = 0;
        if (cookingRel > 1)
            cookingRel = 1;

        ctx.Rectangle(5, 0, 125 * cookingRel, 100);
        ctx.Clip();
        var gradient = new LinearGradient(0, 0, 200, 0);
        gradient.AddColorStop(0, new Color(0, 0.4, 0, 1));
        gradient.AddColorStop(1, new Color(0.2, 0.6, 0.2, 1));
        ctx.SetSource(gradient);
        capi.Gui.Icons.DrawArrowRight(ctx, 0, false, false);
        gradient.Dispose();
        ctx.Restore();
    }

    void SendInvPacket(object packet)
    {
        capi.Network.SendBlockEntityPacket(BlockEntityPosition.X, BlockEntityPosition.Y, BlockEntityPosition.Z, packet);
    }

    void OnTitleBarClose()
    {
        TryClose();
    }

    public override void OnGuiOpened()
    {
        base.OnGuiOpened();
        Inventory.SlotModified += OnInventorySlotModified;
        _screenPos = GetFreePos("smallblockgui");
        OccupyPos("smallblockgui", _screenPos);
        SetupDialog();
    }

    public override void OnGuiClosed()
    {
        Inventory.SlotModified -= OnInventorySlotModified;
        SingleComposer?.GetSlotGrid("crucibleslot")?.OnGuiClosed(capi);
        SingleComposer?.GetSlotGrid("outputslot")?.OnGuiClosed(capi);
        SingleComposer?.GetSlotGrid("ingredientSlots")?.OnGuiClosed(capi);
        capi.Network.SendBlockEntityPacket(BlockEntityPosition, (int)EnumIndFurnacePacket.CloseGui);
        base.OnGuiClosed();
        FreePos("smallblockgui", _screenPos);
    }
}
