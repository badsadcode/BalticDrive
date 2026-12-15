using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Godot;

namespace BalticDrive.World;

/// <summary>The waves (D140): a wind sea of some 17,000 waves summed on the GPU each frame (an inverse FFT, Tessendorf;
/// adapted from Thornwake's OceanFft). Four cascades, each a tile of 256 x 256 points carrying its own band of wave
/// lengths, from 400 m swell to 6 cm ripples. The spectrum is the open Baltic's for the wind now; smaller waters take from
/// each cascade only what they have room for (Shaders/Water/Waves.gdshaderinc). D139 summed 28 sine waves instead: one
/// wave per size, so each size was a row of even ridges and the water looked knitted.</summary>
public sealed class WaveField
{
    private const int N = 256, Log2N = 8, Mips = Log2N + 1, Cascades = 4;
    private const double Period = 600;           // the sea repeats after this many seconds, without a seam
    private const float SeaFetch = 100_000;
    public static readonly float[] Sizes = { 397f, 83f, 17.3f, 4.1f };
    private static readonly float[] Shortest = { 25f, 5f, 1.05f, 0.06f };
    /// <summary>The shader samples every cascade twice, the second time turned and larger, so no tile shows.</summary>
    private const double Turn = 0.45, Larger = 1.618;

    private readonly RenderingDevice _rd;
    private readonly Rid _specPipe, _fftPipe, _assemblePipe, _mipPipe;
    private readonly Rid _specSet, _fftSet, _assembleSetA, _assembleSetB;
    private readonly Rid[] _mipSets = new Rid[Mips - 1];
    private readonly Texture2DArrayRD _move = new(), _slope = new();
    private bool _flip;
    private double _time;

    /// <summary>Null without a rendering device (headless, the Compatibility renderer): the water stays flat.</summary>
    public static WaveField? Create()
    {
        var rd = RenderingServer.GetRenderingDevice();
        if (rd == null) return null;
        try { return new WaveField(rd); }
        catch (Exception e) { Core.Log.Warn("Waters", $"no waves: {e.Message}"); return null; }
    }

    private WaveField(RenderingDevice rd)
    {
        _rd = rd;
        (var specShader, _specPipe) = Pipeline("spectrum");
        (var fftShader, _fftPipe) = Pipeline("fft");
        (var assembleShader, _assemblePipe) = Pipeline("assemble");
        (var mipShader, _mipPipe) = Pipeline("mip");
        const RenderingDevice.DataFormat full = RenderingDevice.DataFormat.R32G32B32A32Sfloat, half = RenderingDevice.DataFormat.R16G16B16A16Sfloat;
        var noise = Texture(full, Cascades, 16, 1, Noise());
        var spec = Texture(full, Cascades * 2, 16);
        var move = Texture(half, Cascades, 8, Mips);
        var slope = Texture(half, Cascades, 8, Mips);
        var foamA = Texture(RenderingDevice.DataFormat.R16Sfloat, Cascades, 2);
        var foamB = Texture(RenderingDevice.DataFormat.R16Sfloat, Cascades, 2);
        var moveMip = new Rid[Mips];
        var slopeMip = new Rid[Mips];
        for (int m = 0; m < Mips; m++)
        {
            // (3 = all layers of one level; not named in the C# enum)
            moveMip[m] = rd.TextureCreateSharedFromSlice(new RDTextureView(), move, 0, (uint)m, 1, (RenderingDevice.TextureSliceType)3);
            slopeMip[m] = rd.TextureCreateSharedFromSlice(new RDTextureView(), slope, 0, (uint)m, 1, (RenderingDevice.TextureSliceType)3);
            if (!moveMip[m].IsValid || !slopeMip[m].IsValid) throw new InvalidOperationException("no mipmap views");
            if (m > 0) _mipSets[m - 1] = Set(mipShader, moveMip[m - 1], moveMip[m], slopeMip[m - 1], slopeMip[m]);
        }
        _specSet = Set(specShader, noise, spec);
        _fftSet = Set(fftShader, spec);
        _assembleSetA = Set(assembleShader, spec, moveMip[0], slopeMip[0], foamA, foamB);
        _assembleSetB = Set(assembleShader, spec, moveMip[0], slopeMip[0], foamB, foamA);
        _move.TextureRdRid = move;
        _slope.TextureRdRid = slope;
    }

    private static float[] Noise()
    {
        var rng = new Random(1890);
        var data = new float[Cascades * N * N * 4];
        for (int i = 0; i < data.Length; i += 4)
        {
            double r = Math.Sqrt(-2 * Math.Log(1 - rng.NextDouble())), a = Math.Tau * rng.NextDouble();
            data[i] = (float)(r * Math.Cos(a)); data[i + 1] = (float)(r * Math.Sin(a));
        }
        return data;
    }

    private (Rid Shader, Rid Pipe) Pipeline(string name)
    {
        var spirv = GD.Load<RDShaderFile>($"res://Shaders/Water/Fft/{name}.glsl").GetSpirV();
        if (!string.IsNullOrEmpty(spirv.CompileErrorCompute)) throw new InvalidOperationException($"{name}: {spirv.CompileErrorCompute}");
        var shader = _rd.ShaderCreateFromSpirV(spirv, name);
        return shader.IsValid ? (shader, _rd.ComputePipelineCreate(shader)) : throw new InvalidOperationException($"{name}: not created");
    }

    private Rid Texture(RenderingDevice.DataFormat format, int layers, int texel, int mips = 1, float[]? content = null)
    {
        var fmt = new RDTextureFormat
        {
            Format = format, Width = N, Height = N, ArrayLayers = (uint)layers, Mipmaps = (uint)mips,
            TextureType = RenderingDevice.TextureType.Type2DArray,
            UsageBits = RenderingDevice.TextureUsageBits.StorageBit | RenderingDevice.TextureUsageBits.SamplingBit | RenderingDevice.TextureUsageBits.CanUpdateBit,
        };
        int bytes = 0;
        for (int m = 0; m < mips; m++) bytes += (N >> m) * (N >> m) * texel;
        var data = new Godot.Collections.Array<byte[]>();      // (D145)
        for (int i = 0; i < layers; i++)
            data.Add(content == null ? new byte[bytes] : MemoryMarshal.AsBytes(content.AsSpan()).Slice(i * bytes, bytes).ToArray());
        var rid = _rd.TextureCreate(fmt, new RDTextureView(), data);
        GC.KeepAlive(data);
        return rid.IsValid ? rid : throw new InvalidOperationException($"texture {format} not created");
    }

    private Rid Set(Rid shader, params Rid[] images)
    {
        var uniforms = new Godot.Collections.Array<RDUniform>();
        for (int i = 0; i < images.Length; i++)
        {
            var u = new RDUniform { UniformType = RenderingDevice.UniformType.Image, Binding = i };
            u.AddId(images[i]);
            uniforms.Add(u);
        }
        var set = _rd.UniformSetCreate(uniforms, shader, 0);
        GC.KeepAlive(uniforms);
        return set;
    }

    /// <summary>Per frame: the waves move on, and the material learns where the moving origin lies in each tile (worked
    /// out in doubles: the world is hundreds of km wide).</summary>
    public void Update(ShaderMaterial water, double delta, Vector2 windDir, float wind)
    {
        _time = (_time + delta) % Period;
        var dir = windDir.Normalized();
        float t = (float)_time, dt = (float)Math.Min(delta, 0.25);
        RenderingServer.CallOnRenderThread(Callable.From(() => Run(t, dt, dir, wind)));

        var at = new Vector4[Cascades];
        double ox = WorldOrigin.X, oz = WorldOrigin.Z, c = Math.Cos(Turn), s = Math.Sin(Turn);
        static float Part(double v) => (float)(v - Math.Floor(v));
        for (int i = 0; i < Cascades; i++)
            at[i] = new Vector4(Part(ox / Sizes[i]), Part(oz / Sizes[i]),
                Part((c * ox - s * oz) / (Sizes[i] * Larger)), Part((s * ox + c * oz) / (Sizes[i] * Larger)));
        water.SetShaderParameter("wave_move", _move);
        water.SetShaderParameter("wave_slope", _slope);
        water.SetShaderParameter("wave_tile", new Vector4(Sizes[0], Sizes[1], Sizes[2], Sizes[3]));
        water.SetShaderParameter("wave_at", at);
        water.SetShaderParameter("wave_turn", new Vector3((float)c, (float)s, (float)Larger));
        water.SetShaderParameter("wind_dir", dir);
    }

    private void Run(float t, float dt, Vector2 dir, float wind)
    {
        long list = _rd.ComputeListBegin();
        void Use(Rid pipe, Rid set) { _rd.ComputeListBindComputePipeline(list, pipe); _rd.ComputeListBindUniformSet(list, set, 0); }
        void Push<T>(params T[] v) where T : struct { var b = MemoryMarshal.AsBytes(v.AsSpan()); _rd.ComputeListSetPushConstant(list, b, (uint)b.Length); }

        Use(_specPipe, _specSet);
        Push(Sizes[0], Sizes[1], Sizes[2], Sizes[3], Shortest[0], Shortest[1], Shortest[2], Shortest[3],
            t, N, (float)Period, wind, dir.X, dir.Y, SeaFetch, 0f);
        _rd.ComputeListDispatch(list, N / 16, N / 16, Cascades);
        _rd.ComputeListAddBarrier(list);
        Use(_fftPipe, _fftSet);
        for (uint vertical = 0; vertical < 2; vertical++)
        {
            Push(vertical, (uint)Log2N, 0u, 0u);
            _rd.ComputeListDispatch(list, 1, N, Cascades * 2);
            _rd.ComputeListAddBarrier(list);
        }
        Use(_assemblePipe, _flip ? _assembleSetB : _assembleSetA);
        _flip = !_flip;
        Push(Sizes[0], Sizes[1], Sizes[2], Sizes[3], dir.X * wind * 0.03f * dt, dir.Y * wind * 0.03f * dt, 1.1f, N,
            0.72f, 4f, MathF.Exp(-dt * 0.35f), 0f);
        _rd.ComputeListDispatch(list, N / 16, N / 16, Cascades);
        _rd.ComputeListAddBarrier(list);
        for (int m = 1; m < Mips; m++)
        {
            uint size = (uint)(N >> m), groups = Math.Max(1, (size + 7) / 8);
            Use(_mipPipe, _mipSets[m - 1]);
            Push(size, 0u, 0u, 0u);
            _rd.ComputeListDispatch(list, groups, groups, Cascades);
            _rd.ComputeListAddBarrier(list);
        }
        _rd.ComputeListEnd();
    }
}
