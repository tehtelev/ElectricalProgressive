using System;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace ElectricalProgressive.Construction;

/// <summary>
/// Общие утилиты для машинной сборки: тинт blueprint, FlatTexSource, поворот.
/// Вынесен из BE и PlacementPreview для устранения дублирования (~110 строк).
/// </summary>
public static class MachineConstructMeshUtils
{
    public static readonly AssetLocation FlatTexLoc =
        new("electricalprogressivecore", "block/blueprint-flat");

    public static TextureAtlasPosition? FlatTexPos { get; set; }

    /// <summary>
    /// Тинт полной mesh-геометрии в синий blueprint (с luminance-based shading).
    /// default(75,135,190,255) — стандартный цвет blueprint мода.
    /// </summary>
    public static MeshData TintBlueprint(MeshData solid, TextureAtlasPosition flat,
        byte fillR = 75, byte fillG = 135, byte fillB = 190, byte fillA = 255)
    {
        var mesh = solid.Clone();

        // uv → центр (одна точка текстуры на весь меш)
        var uv = mesh.Uv;
        if (uv != null)
        {
            for (var i = 0; i < mesh.VerticesCount; i++)
            {
                uv[i * 2]     = 0.5f;
                uv[i * 2 + 1] = 0.5f;
            }
        }

        mesh.SetTexPos(flat);
        mesh.TextureIds       = [flat.atlasTextureId];
        if (mesh.TextureIndices == null || mesh.TextureIndices.Length < mesh.VerticesCount)
            mesh.TextureIndices = new byte[mesh.VerticesCount];
        mesh.TextureIndices.Fill((byte)0);

        if (mesh.ClimateColorMapIds is { Length: > 0 })
            mesh.ClimateColorMapIds.Fill((byte)0);
        if (mesh.SeasonColorMapIds is { Length: > 0 })
            mesh.SeasonColorMapIds.Fill((byte)0);

        // luminance-based tint
        var rgba = mesh.Rgba;
        if (rgba is { Length: >= 4 })
        {
            for (var vi = 0; vi < mesh.VerticesCount; vi++)
            {
                var i = vi * 4;
                var lum = (rgba[i] + rgba[i + 1] + rgba[i + 2]) / (3f * 255f);
                var shade = 0.62f + lum * 0.38f;
                var col = ColorUtil.ColorFromRgba(
                    GameMath.Clamp((int)(fillR * shade), 0, 255),
                    GameMath.Clamp((int)(fillG * shade), 0, 255),
                    GameMath.Clamp((int)(fillB * shade), 0, 255),
                    fillA);
                rgba[i]     = (byte)col;
                rgba[i + 1] = (byte)(col >> 8);
                rgba[i + 2] = (byte)(col >> 16);
                rgba[i + 3] = (byte)(col >> 24);
            }
        }

        // render pass + glow/Z-offset flags (identical в обоих местах)
        SetRenderPass(mesh, EnumChunkRenderPass.OpaqueNoCull);
        if (mesh.Flags is { Length: > 0 })
        {
            for (var i = 0; i < mesh.Flags.Length && i < mesh.VerticesCount; i++)
            {
                var f = mesh.Flags[i] & ~VertexFlags.GlowLevelBitMask;
                f |= 18 & VertexFlags.GlowLevelBitMask;
                f = (f & VertexFlags.ClearZOffsetMask) | (6 << VertexFlags.ZOffsetBitPos);
                mesh.Flags[i] = f;
            }
        }

        return mesh;
    }

    /// <summary>
    /// ITexPositionSource, который всегда возвращает одну позицию текстуры.
    /// Используется для flat-blueprint-текстуры (одна точка на весь меш).
    /// </summary>
    public sealed class FlatTexSource : ITexPositionSource
    {
        private readonly TextureAtlasPosition _flat;
        private readonly Size2i _atlasSize;

        public FlatTexSource(ICoreClientAPI capi, TextureAtlasPosition flat)
        {
            _flat = flat;
            _atlasSize = capi.BlockTextureAtlas.Size;
        }

        public Size2i AtlasSize => _atlasSize;
        public TextureAtlasPosition this[string textureCode] => _flat;
    }

    /// <summary>
    /// Y-rotation блока в градусах (0/90/180/270) по его variant["side"].
    /// </summary>
    public static int GetBlockRotationY(Block block)
    {
        var side = block.Variant != null && block.Variant.ContainsKey("side")
            ? block.Variant["side"]
            : "north";
        var adjustedIndex = ((BlockFacing.FromCode(side)?.HorizontalAngleIndex ?? 1) + 3) & 3;
        return adjustedIndex * 90;
    }

    public static void SetRenderPass(MeshData mesh, EnumChunkRenderPass pass)
    {
        var ipf = mesh.IndicesPerFace > 0 ? mesh.IndicesPerFace : 3;
        var faces = Math.Max(1, mesh.IndicesCount / ipf);
        if (faces * ipf != mesh.IndicesCount && mesh.IndicesCount > 0)
            faces = Math.Max(1, mesh.IndicesCount / 3);

        if (mesh.RenderPassesAndExtraBits == null || mesh.RenderPassesAndExtraBits.Length != faces)
            mesh.RenderPassesAndExtraBits = new short[faces];
        mesh.RenderPassesAndExtraBits.Fill((short)pass);
    }
}
