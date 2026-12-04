using Vintagestory.API.Client;
using Vintagestory.API.MathTools;

namespace ElectricalProgressive.Content.Block.EBlastFurnace;

/// <summary>
/// Спираль Cube52 отдельно от аниматора. Накал — тот же, что у горна:
/// вершины с glow 255, без температурного перекраса.
/// </summary>
public class BlastFurnaceCoilRenderer : IRenderer
{
    private readonly ICoreClientAPI _capi;
    private readonly BlockEntityEBlastFurnace _be;
    private readonly Matrixf _modelMat = new();
    private MultiTextureMeshRef? _coldRef;
    private MultiTextureMeshRef? _hotRef;

    public double RenderOrder => 0.51;
    public int RenderRange => 48;

    public BlastFurnaceCoilRenderer(ICoreClientAPI capi, BlockEntityEBlastFurnace be)
    {
        _capi = capi;
        _be = be;
    }

    public void SetMeshes(MeshData? cold, MeshData? hot)
    {
        _coldRef?.Dispose();
        _hotRef?.Dispose();
        _coldRef = Upload(cold);
        _hotRef = Upload(hot);
    }

    private MultiTextureMeshRef? Upload(MeshData? mesh)
    {
        if (mesh == null || mesh.VerticesCount <= 0)
            return null;
        return _capi.Render.UploadMultiTextureMesh(mesh);
    }

    public void OnRenderFrame(float dt, EnumRenderStage stage)
    {
        var mesh = _be.IsConsumingEnergy() ? _hotRef : _coldRef;
        if (mesh == null)
            return;

        var player = _capi.World.Player?.Entity;
        if (player == null)
            return;

        var pos = _be.Pos;
        var cam = player.CameraPos;
        var light = _capi.World.BlockAccessor.GetLightRGBs(pos.X, pos.Y, pos.Z);
        var yaw = _be.GetRotation() * GameMath.DEG2RAD;

        var prog = _capi.Render.StandardShader;
        prog.Use();
        prog.RgbaAmbientIn = _capi.Render.AmbientColor;
        prog.RgbaFogIn = _capi.Render.FogColor;
        prog.FogMinIn = _capi.Render.FogMin;
        prog.FogDensityIn = _capi.Render.FogDensity;
        prog.RgbaLightIn = light;
        prog.RgbaGlowIn = new Vec4f(0f, 0f, 0f, 0f);
        prog.RgbaTint = ColorUtil.WhiteArgbVec;
        prog.ExtraGlow = 0;
        prog.TempGlowMode = 0;
        prog.DontWarpVertices = 1;
        prog.AddRenderFlags = 0;
        prog.NormalShaded = 1;
        prog.AlphaTest = 0.05f;
        prog.OverlayOpacity = 0f;
        prog.ExtraZOffset = 0f;
        prog.ViewMatrix = _capi.Render.CameraMatrixOriginf;
        prog.ProjectionMatrix = _capi.Render.CurrentProjectionMatrix;

        // Тот же поворот, что у аниматора корпуса: вокруг низа блока.
        _modelMat.Identity()
            .Translate(pos.X - cam.X, pos.InternalY - cam.Y, pos.Z - cam.Z)
            .Translate(0.5f, 0f, 0.5f)
            .RotateY(yaw)
            .Translate(-0.5f, 0f, -0.5f);
        prog.ModelMatrix = _modelMat.Values;

        _capi.Render.GlDisableCullFace();
        _capi.Render.RenderMultiTextureMesh(mesh, "tex");
        _capi.Render.GlEnableCullFace();
        prog.Stop();
    }

    public void Dispose()
    {
        _coldRef?.Dispose();
        _hotRef?.Dispose();
        _coldRef = null;
        _hotRef = null;
        _capi.Event.UnregisterRenderer(this, EnumRenderStage.Opaque);
    }
}
