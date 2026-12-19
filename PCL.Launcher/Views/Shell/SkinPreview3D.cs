using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using PCL.UI.Controls;
using SkiaSharp;

namespace PCL.Views.Shell;

/// <summary>
/// 轻量的 Minecraft 皮肤全身预览。沿用 skinview3d 的盒体 UV 布局，用 Skia 在 CPU 上投影贴图，
/// 不引入 WebView 或浏览器内核。支持鼠标/触摸拖动旋转，双指不缩放。
/// </summary>
public sealed class SkinPreview3D : Control
{
    private const float CameraDistance = 72f;
    private const float ModelCenterY = 16f;

    private readonly List<ModelFace> _faces = [];
    private SKBitmap? _skinBitmap;
    private SKShader? _skinShader;
    private SKBitmap? _capeBitmap;
    private SKShader? _capeShader;
    private WriteableBitmap? _frame;
    private bool _slim;
    private bool _dragging;
    private Point _lastPointer;
    private double _yaw = 0.38d;
    private double _pitch = 0.10d;
    private int _loadRevision;
    private int _capeRevision;

    public SkinPreview3D()
    {
        ClipToBounds = true;
        Cursor = new Cursor(StandardCursorType.Hand);
        SizeChanged += (_, _) => RenderFrame();
        PointerPressed += OnPointerPressed;
        PointerMoved += OnPointerMoved;
        PointerReleased += OnPointerReleased;
        PointerCaptureLost += (_, _) => _dragging = false;
        DoubleTapped += (_, e) =>
        {
            if (!Interactive) return;
            _yaw = InitialYaw;
            _pitch = 0.10d;
            RenderFrame();
            e.Handled = true;
        };
    }

    /// <summary>卡片缩略图使用固定正面；大预览允许拖动旋转。</summary>
    public bool Interactive { get; set; } = true;

    public double InitialYaw { get; set; } = 0.38d;

    public bool HasSkin => _skinBitmap is not null;

    public async Task SetSkinAsync(string? address)
    {
        var revision = Interlocked.Increment(ref _loadRevision);
        if (string.IsNullOrWhiteSpace(address))
        {
            Clear();
            return;
        }

        SKBitmap? decoded = null;
        try
        {
            await using var stream = await OpenSkinStreamAsync(address).ConfigureAwait(false);
            if (stream is null) return;
            decoded = SKBitmap.Decode(stream);
            if (decoded is null || decoded.Width < 64 || decoded.Height < 32)
            {
                decoded?.Dispose();
                return;
            }
        }
        catch
        {
            decoded?.Dispose();
            return;
        }

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (revision != _loadRevision)
            {
                decoded.Dispose();
                return;
            }

            _skinShader?.Dispose();
            _skinBitmap?.Dispose();
            _skinBitmap = decoded;
            _slim = IsSlimSkin(decoded);
            _skinShader = SKShader.CreateBitmap(
                decoded,
                SKShaderTileMode.Clamp,
                SKShaderTileMode.Clamp);
            BuildModel();
            RenderFrame();
        });
    }

    public void Clear()
    {
        _loadRevision++;
        _capeRevision++;
        _skinShader?.Dispose();
        _skinShader = null;
        _skinBitmap?.Dispose();
        _skinBitmap = null;
        _capeShader?.Dispose();
        _capeShader = null;
        _capeBitmap?.Dispose();
        _capeBitmap = null;
        _faces.Clear();
        _frame = null;
        InvalidateVisual();
    }

    /// <summary>
    /// 设置或移除披风贴图。披风与角色共用透视、深度排序和阴影；传入空地址即可移除。
    /// 标准 64×32 披风与高清等比贴图都使用左上角 32×16 活跃区域。
    /// </summary>
    public async Task SetCapeAsync(string? address)
    {
        var revision = Interlocked.Increment(ref _capeRevision);
        SKBitmap? decoded = null;
        if (!string.IsNullOrWhiteSpace(address))
        {
            try
            {
                await using var stream = await OpenSkinStreamAsync(address).ConfigureAwait(false);
                if (stream is not null)
                {
                    decoded = SKBitmap.Decode(stream);
                    if (decoded is null || decoded.Width < 32 || decoded.Height < 16)
                    {
                        decoded?.Dispose();
                        decoded = null;
                    }
                }
            }
            catch
            {
                decoded?.Dispose();
                decoded = null;
            }
        }

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (revision != _capeRevision)
            {
                decoded?.Dispose();
                return;
            }

            _capeShader?.Dispose();
            _capeShader = null;
            _capeBitmap?.Dispose();
            _capeBitmap = decoded;
            if (decoded is not null)
            {
                _capeShader = SKShader.CreateBitmap(
                    decoded,
                    SKShaderTileMode.Clamp,
                    SKShaderTileMode.Clamp);
            }
            BuildModel();
            RenderFrame();
        });
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (_frame is null || Bounds.Width <= 0d || Bounds.Height <= 0d) return;
        context.DrawImage(
            _frame,
            new Rect(0d, 0d, _frame.PixelSize.Width, _frame.PixelSize.Height),
            new Rect(0d, 0d, Bounds.Width, Bounds.Height));
    }

    private static async Task<Stream?> OpenSkinStreamAsync(string address)
    {
        if (address.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            var local = await MyImage.DownloadImageAsync(address).ConfigureAwait(false);
            return !string.IsNullOrWhiteSpace(local) && File.Exists(local)
                ? File.OpenRead(local)
                : null;
        }

        if (address.StartsWith("avares://", StringComparison.OrdinalIgnoreCase))
        {
            var uri = new Uri(address, UriKind.Absolute);
            return AssetLoader.Exists(uri) ? AssetLoader.Open(uri) : null;
        }

        return File.Exists(address) ? File.OpenRead(address) : null;
    }

    private static bool IsSlimSkin(SKBitmap bitmap)
    {
        if (bitmap.Width < 64 || bitmap.Height < 64) return false;
        try
        {
            for (var y = 16; y < 32; y++)
                for (var x = 54; x < 56; x++)
                    if (bitmap.GetPixel(x, y).Alpha != 0)
                        return false;
            for (var y = 48; y < 64; y++)
                for (var x = 46; x < 48; x++)
                    if (bitmap.GetPixel(x, y).Alpha != 0)
                        return false;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!Interactive || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _dragging = true;
        _lastPointer = e.GetPosition(this);
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    private void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_dragging) return;
        var point = e.GetPosition(this);
        var delta = point - _lastPointer;
        _lastPointer = point;
        _yaw += delta.X * 0.012d;
        _pitch = Math.Clamp(_pitch + delta.Y * 0.008d, -0.50d, 0.72d);
        RenderFrame();
        e.Handled = true;
    }

    private void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    private void RenderFrame()
    {
        if (_skinShader is null || Bounds.Width <= 0d || Bounds.Height <= 0d)
        {
            InvalidateVisual();
            return;
        }

        var scaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1d;
        var width = Math.Max(1, (int)Math.Round(Bounds.Width * scaling));
        var height = Math.Max(1, (int)Math.Round(Bounds.Height * scaling));
        if (_frame is null
            || _frame.PixelSize.Width != width
            || _frame.PixelSize.Height != height)
        {
            _frame?.Dispose();
            _frame = new WriteableBitmap(
                new PixelSize(width, height),
                new Vector(96d * scaling, 96d * scaling),
                PixelFormat.Bgra8888,
                AlphaFormat.Premul);
        }

        using var surface = new SKBitmap(
            new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(surface))
        {
            canvas.Clear(SKColors.Transparent);
            DrawModel(canvas, width, height);
        }

        var pixels = surface.Bytes;
        using (var framebuffer = _frame.Lock())
        {
            var rowLength = width * 4;
            for (var y = 0; y < height; y++)
                Marshal.Copy(pixels, y * surface.RowBytes, framebuffer.Address + y * framebuffer.RowBytes, rowLength);
        }
        InvalidateVisual();
    }

    private void DrawModel(SKCanvas canvas, int width, int height)
    {
        var scale = MathF.Min(width / 21f, height / 41f);
        var focal = CameraDistance * scale;
        var centerX = width * 0.5f;
        var centerY = height * 0.515f;
        var cosYaw = MathF.Cos((float)_yaw);
        var sinYaw = MathF.Sin((float)_yaw);
        var cosPitch = MathF.Cos((float)_pitch);
        var sinPitch = MathF.Sin((float)_pitch);

        // 脚下柔和的椭圆影子，让角色不是悬浮在空白上。
        using (var shadowPaint = new SKPaint
               {
                   IsAntialias = true,
                   Color = new SKColor(0, 0, 0, 46),
                   MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, Math.Max(1f, scale * 1.15f))
               })
        {
            canvas.DrawOval(
                centerX,
                centerY + scale * 16.4f,
                scale * 7.8f,
                scale * 1.55f,
                shadowPaint);
        }

        var projected = new List<ProjectedFace>(_faces.Count);
        foreach (var face in _faces)
        {
            var points = new PointF[4];
            var depth = 0f;
            for (var i = 0; i < 4; i++)
            {
                var x = face.Positions[i * 3];
                var y = face.Positions[i * 3 + 1] - ModelCenterY;
                var z = face.Positions[i * 3 + 2];
                var rx = x * cosYaw + z * sinYaw;
                var rz = -x * sinYaw + z * cosYaw;
                var ry = y * cosPitch - rz * sinPitch;
                rz = y * sinPitch + rz * cosPitch;
                var projection = focal / (CameraDistance - rz);
                points[i] = new PointF(centerX + rx * projection, centerY - ry * projection);
                depth += rz;
            }

            var nx = face.Normal[0];
            var ny = face.Normal[1];
            var nz = face.Normal[2];
            var rnx = nx * cosYaw + nz * sinYaw;
            var rnz = -nx * sinYaw + nz * cosYaw;
            var rny = ny * cosPitch - rnz * sinPitch;
            rnz = ny * sinPitch + rnz * cosPitch;
            // 模型中心在原点附近，相机位于 (0, 0, CameraDistance)。背向相机的面不绘制。
            var facing = rnx * 0f + rny * 0f + rnz * CameraDistance;
            if (facing <= 0f) continue;
            projected.Add(new ProjectedFace(points, depth * 0.25f, face.Uvs, face.IsCape));
        }

        projected.Sort((left, right) => left.Depth.CompareTo(right.Depth));
        using var skinPaint = new SKPaint
        {
            IsAntialias = true,
            Shader = _skinShader
        };
        using var capePaint = _capeShader is null
            ? null
            : new SKPaint
            {
                IsAntialias = true,
                Shader = _capeShader
            };
        foreach (var face in projected)
        {
            var paint = face.IsCape ? capePaint : skinPaint;
            if (paint is null) continue;
            var vertices = new[]
            {
                new SKPoint(face.Points[0].X, face.Points[0].Y),
                new SKPoint(face.Points[1].X, face.Points[1].Y),
                new SKPoint(face.Points[2].X, face.Points[2].Y),
                new SKPoint(face.Points[1].X, face.Points[1].Y),
                new SKPoint(face.Points[3].X, face.Points[3].Y),
                new SKPoint(face.Points[2].X, face.Points[2].Y)
            };
            var texture = new[]
            {
                new SKPoint(face.Uvs[0], face.Uvs[1]),
                new SKPoint(face.Uvs[2], face.Uvs[3]),
                new SKPoint(face.Uvs[4], face.Uvs[5]),
                new SKPoint(face.Uvs[2], face.Uvs[3]),
                new SKPoint(face.Uvs[6], face.Uvs[7]),
                new SKPoint(face.Uvs[4], face.Uvs[5])
            };
            canvas.DrawVertices(SKVertexMode.Triangles, vertices, texture, null, paint);
        }
    }

    private void BuildModel()
    {
        _faces.Clear();
        if (_skinBitmap is null) return;
        var uvScale = _skinBitmap.Width / 64f;
        var hasLayers = _skinBitmap.Height >= 64;

        AddBox(0f, 28f, 0f, 8f, 8f, 8f, 0, 0, 8, 8, 8, uvScale);
        AddBox(0f, 28f, 0f, 9f, 9f, 9f, 32, 0, 8, 8, 8, uvScale);
        AddBox(0f, 18f, 0f, 8f, 12f, 4f, 16, 16, 8, 12, 4, uvScale);
        if (hasLayers)
            AddBox(0f, 18f, 0f, 8.5f, 12.5f, 4.5f, 16, 32, 8, 12, 4, uvScale);

        var armWidth = _slim ? 3f : 4f;
        var armCenter = _slim ? 5.5f : 6f;
        AddBox(-armCenter, 18f, 0f, armWidth, 12f, 4f, 40, 16, _slim ? 3 : 4, 12, 4, uvScale);
        AddBox(armCenter, 18f, 0f, armWidth, 12f, 4f, 32, 48, _slim ? 3 : 4, 12, 4, uvScale);
        if (hasLayers)
        {
            AddBox(-armCenter, 18f, 0f, armWidth + 0.5f, 12.5f, 4.5f, 40, 32, _slim ? 3 : 4, 12, 4, uvScale);
            AddBox(armCenter, 18f, 0f, armWidth + 0.5f, 12.5f, 4.5f, 48, 48, _slim ? 3 : 4, 12, 4, uvScale);
        }

        AddBox(-1.9f, 6f, -0.1f, 4f, 12f, 4f, 0, 16, 4, 12, 4, uvScale);
        AddBox(1.9f, 6f, -0.1f, 4f, 12f, 4f, 16, 48, 4, 12, 4, uvScale);
        if (hasLayers)
        {
            AddBox(-1.9f, 6f, -0.1f, 4.5f, 12.5f, 4.5f, 0, 32, 4, 12, 4, uvScale);
            AddBox(1.9f, 6f, -0.1f, 4.5f, 12.5f, 4.5f, 0, 48, 4, 12, 4, uvScale);
        }

        // 披风只在档案确实有激活贴图时加入；透明贴图不会留下占位色块。
        if (_capeShader is not null && _capeBitmap is not null)
            AddCape(_capeBitmap.Width / 64f);
    }

    /// <summary>
    /// 按 skinview3d 的 CapeObject 变换生成披风：10×16×1 的薄盒体从肩部挂下，
    /// 绕 X 轴后倾 10.8°，绕 Y 轴翻转使外侧朝向角色背后。顶点参与同一套眼睛/俯仰投影和深度排序。
    /// </summary>
    private void AddCape(float uvScale)
    {
        const float angle = 10.8f * MathF.PI / 180f;
        var cos = MathF.Cos(angle);
        var sin = MathF.Sin(angle);

        float[] Transform(float x, float y, float z)
        {
            // 薄盒体在披风组内的偏移为 (0, -8, 0.5)；组先绕 Y 轴 180°，再后倾并移到肩后。
            var flippedX = -x;
            var localY = y - 8f;
            var flippedZ = -(z + 0.5f);
            return [flippedX, localY * cos - flippedZ * sin + 24f, localY * sin + flippedZ * cos - 2f];
        }

        float[] RotateNormal(float x, float y, float z)
        {
            var flippedX = -x;
            var flippedZ = -z;
            return [flippedX, y * cos - flippedZ * sin, y * sin + flippedZ * cos];
        }

        const float x0 = -5f, x1 = 5f, y0 = -8f, y1 = 8f, z0 = -0.5f, z1 = 0.5f;
        // 披风贴图为 64×32，UV 同样由 skinview3d 的 setCapeUVs 推出（u=0, v=0, width=10, height=16, depth=1）。
        AddFace(
            [.. Transform(x1, y1, z0), .. Transform(x0, y1, z0), .. Transform(x1, y0, z0), .. Transform(x0, y0, z0)],
            RotateNormal(0f, 0f, -1f),
            Rect(12, 1, 10, 16),
            uvScale,
            true);
        AddFace(
            [.. Transform(x0, y1, z1), .. Transform(x1, y1, z1), .. Transform(x0, y0, z1), .. Transform(x1, y0, z1)],
            RotateNormal(0f, 0f, 1f),
            Rect(1, 1, 10, 16),
            uvScale,
            true);
        AddFace(
            [.. Transform(x1, y1, z1), .. Transform(x1, y1, z0), .. Transform(x1, y0, z1), .. Transform(x1, y0, z0)],
            RotateNormal(1f, 0f, 0f),
            Rect(11, 1, 1, 16),
            uvScale,
            true);
        AddFace(
            [.. Transform(x0, y1, z0), .. Transform(x0, y1, z1), .. Transform(x0, y0, z0), .. Transform(x0, y0, z1)],
            RotateNormal(-1f, 0f, 0f),
            Rect(0, 1, 1, 16),
            uvScale,
            true);
        AddFace(
            [.. Transform(x0, y1, z0), .. Transform(x1, y1, z0), .. Transform(x0, y1, z1), .. Transform(x1, y1, z1)],
            RotateNormal(0f, 1f, 0f),
            Rect(1, 0, 10, 1),
            uvScale,
            true);
    }

    private void AddBox(
        float centerX,
        float centerY,
        float centerZ,
        float width,
        float height,
        float depth,
        int u,
        int v,
        int textureWidth,
        int textureHeight,
        int textureDepth,
        float uvScale)
    {
        var x0 = centerX - width * 0.5f;
        var x1 = centerX + width * 0.5f;
        var y0 = centerY - height * 0.5f;
        var y1 = centerY + height * 0.5f;
        var z0 = centerZ - depth * 0.5f;
        var z1 = centerZ + depth * 0.5f;
        var w = textureWidth;
        var h = textureHeight;
        var d = textureDepth;

        // 纹理布局与 skinview3d 的 setSkinUVs 完全一致。
        AddFace(
            [x1, y1, z0, x0, y1, z0, x1, y0, z0, x0, y0, z0],
            [0f, 0f, -1f],
            Rect(u + w + 2 * d, v + d, w, h),
            uvScale);
        AddFace(
            [x0, y1, z1, x1, y1, z1, x0, y0, z1, x1, y0, z1],
            [0f, 0f, 1f],
            Rect(u + d, v + d, w, h),
            uvScale);
        AddFace(
            [x1, y1, z1, x1, y1, z0, x1, y0, z1, x1, y0, z0],
            [1f, 0f, 0f],
            Rect(u + w + d, v + d, d, h),
            uvScale);
        AddFace(
            [x0, y1, z0, x0, y1, z1, x0, y0, z0, x0, y0, z1],
            [-1f, 0f, 0f],
            Rect(u, v + d, d, h),
            uvScale);
        AddFace(
            [x0, y1, z0, x1, y1, z0, x0, y1, z1, x1, y1, z1],
            [0f, 1f, 0f],
            Rect(u + d, v, w, d),
            uvScale);
    }

    private static float[] Rect(int x, int y, int width, int height)
    {
        return [x, y, x + width, y, x, y + height, x + width, y + height];
    }

    private void AddFace(
        float[] positions,
        float[] normal,
        float[] uv,
        float uvScale,
        bool isCape = false)
    {
        for (var i = 0; i < uv.Length; i++)
            uv[i] *= uvScale;
        _faces.Add(new ModelFace(positions, normal, uv, isCape));
    }

    private readonly record struct ModelFace(float[] Positions, float[] Normal, float[] Uvs, bool IsCape);

    private readonly record struct ProjectedFace(PointF[] Points, float Depth, float[] Uvs, bool IsCape);

    private readonly record struct PointF(float X, float Y);
}
