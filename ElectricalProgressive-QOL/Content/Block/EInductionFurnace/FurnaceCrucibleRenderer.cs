using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ElectricalProgressive.Content.Block.EInductionFurnace;

/// <summary>
/// Тигель рисуется отдельно от чанка, тем же атласом глины, что и в костре.
/// Пока катушки крутятся, чанковый меш печи скрыт, поэтому тигель живёт в IRenderer.
/// </summary>
public class FurnaceCrucibleRenderer : IRenderer
{
    readonly ICoreClientAPI _capi;
    readonly BlockEntityEInductionFurnace _be;
    readonly Matrixf _modelMat = new();
    MultiTextureMeshRef? _meshRef;

    public ItemStack? ContentStack { get; private set; }

    public double RenderOrder => 0.5;
    public int RenderRange => 48;

    public FurnaceCrucibleRenderer(ICoreClientAPI capi, BlockEntityEInductionFurnace be)
    {
        _capi = capi;
        _be = be;
    }

    public void SetContents(ItemStack stack)
    {
        ContentStack = stack.Clone();
        _meshRef?.Dispose();
        _meshRef = null;

        var block = stack.Block as Vintagestory.API.Common.Block;
        if (block?.Shape == null)
            return;

        MeshData mesh;
        var clay = ClayAtlasPosition(block);
        if (clay != null)
        {
            _capi.Tesselator.TesselateShape(
                "eindfurnace-crucible",
                block.Code,
                block.Shape,
                out mesh,
                new ClayTextureSource(_capi, clay));
        }
        else
        {
            _capi.Tesselator.TesselateBlock(block, out mesh);
        }

        if (mesh == null || mesh.VerticesCount == 0)
            return;

        _meshRef = _capi.Render.UploadMultiTextureMesh(mesh);
    }

    public void Clear()
    {
        ContentStack = null;
        _meshRef?.Dispose();
        _meshRef = null;
    }

    public void OnRenderFrame(float deltaTime, EnumRenderStage stage)
    {
        if (_meshRef == null || ContentStack?.Collectible == null)
            return;

        var pos = _be.Pos;
        var cam = _capi.World.Player.Entity.CameraPos;
        var light = _capi.World.BlockAccessor.GetLightRGBs(pos.X, pos.Y, pos.Z);
        // Живой стак, как в слоте. Копия для меша температуру не хранит.
        var live = _be.VisibleCrucible();
        var temp = live?.Collectible == null ? 0 : (int)live.Collectible.GetTemperature(_capi.World, live);
        var hot = live?.Attributes?.HasAttribute("temperature") == true;
        var extraGlow = GameMath.Clamp((temp - 550) / 2, 0, 255);
        var incand = ColorUtil.GetIncandescenceColorAsColor4f(temp);

        var prog = _capi.Render.StandardShader;
        prog.Use();
        prog.RgbaAmbientIn = _capi.Render.AmbientColor;
        prog.RgbaFogIn = _capi.Render.FogColor;
        prog.FogMinIn = _capi.Render.FogMin;
        prog.FogDensityIn = _capi.Render.FogDensity;
        prog.RgbaLightIn = light;
        prog.RgbaGlowIn = hot
            ? new Vec4f(incand[0], incand[1], incand[2], extraGlow / 255f)
            : new Vec4f(0, 0, 0, 0);
        prog.RgbaTint = ColorUtil.WhiteArgbVec;
        prog.ExtraGlow = extraGlow;
        prog.TempGlowMode = hot ? 1 : 0;
        prog.DontWarpVertices = 1;
        prog.AddRenderFlags = 0;
        prog.NormalShaded = 1;
        prog.AlphaTest = 0.05f;
        prog.OverlayOpacity = 0f;
        prog.ViewMatrix = _capi.Render.CameraMatrixOriginf;
        prog.ProjectionMatrix = _capi.Render.CurrentProjectionMatrix;

        var yaw = _be.FacingRotation() * GameMath.DEG2RAD;
        var scale = BlockEntityEInductionFurnace.CrucibleScale;
        // Масштаб вокруг низа тигля, чтобы он рос вверх и в стороны и оставался на площадке.
        _modelMat.Identity()
            .Translate(pos.X - cam.X, pos.InternalY - cam.Y, pos.Z - cam.Z)
            .Translate(0.5f, 0f, 0.5f)
            .RotateY(yaw)
            .Translate(-0.5f, 0f, -0.5f)
            .Translate(0.5f, BlockEntityEInductionFurnace.CrucibleRestY, -0.5f)
            .Translate(0.5f, 0f, 0.5f)
            .Scale(scale, scale, scale)
            .Translate(-0.5f, 0f, -0.5f);
        prog.ModelMatrix = _modelMat.Values;

        _capi.Render.GlDisableCullFace();
        _capi.Render.RenderMultiTextureMesh(_meshRef, "tex");
        _capi.Render.GlEnableCullFace();
        prog.Stop();
    }

    public void Dispose()
    {
        _capi.Event.UnregisterRenderer(this, EnumRenderStage.Opaque);
        Clear();
    }

    TextureAtlasPosition? ClayAtlasPosition(Vintagestory.API.Common.Block block)
    {
        if (block.Textures == null || !block.Textures.TryGetValue("all", out var clay) || clay.Baked == null)
            return null;

        var positions = _capi.BlockTextureAtlas.Positions;
        var subId = clay.Baked.TextureSubId;
        if (subId < 0 || subId >= positions.Length)
            return null;

        return positions[subId];
    }

    sealed class ClayTextureSource : ITexPositionSource
    {
        readonly TextureAtlasPosition _pos;

        public ClayTextureSource(ICoreClientAPI capi, TextureAtlasPosition pos)
        {
            _pos = pos;
            AtlasSize = capi.BlockTextureAtlas.Size;
        }

        public Size2i AtlasSize { get; }

        public TextureAtlasPosition this[string textureCode] => _pos;
    }
}
