using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using OpenFinger.Control.Preview;
using Color = System.Windows.Media.Color;

namespace OpenFinger.Control.Pages;

/// <summary>
/// 预览页：加载 SteamVR 自带的 vr_glove 手套模型（slim 版）做双手渲染。
/// 姿态由 HandPose（与驱动同一套 31 骨表）生成，CPU 蒙皮后写回 WPF 网格。
/// 模型不随包分发，运行时从本地 SteamVR 目录读取；找不到时退回占位模型。
/// </summary>
public partial class PreviewPage : UserControl
{
    private static readonly TimeSpan PoseInterval = TimeSpan.FromMilliseconds(33);
    private static readonly TimeSpan LiveDataTimeout = TimeSpan.FromSeconds(1);

    private readonly Model3DGroup _sceneRoot = new();
    private readonly PerspectiveCamera _camera = new()
    {
        FieldOfView = 30,
        UpDirection = new Vector3D(0, 1, 0),
    };

    private readonly List<SkinnedGlove> _gloves = new();
    private readonly List<Transform3D> _gloveTransforms = new();
    private readonly float[] _liveCurls = new float[5];

    private readonly List<SkeletonVisual> _skeletons = new();

    private SkinnedGlove? _leftGlove;
    private SkinnedGlove? _rightGlove;
    private DateTime _lastPoseUtc = DateTime.MinValue;
    private DateTime _lastLiveUpdateUtc = DateTime.MinValue;
    private bool _suppressSliderEvent;

    private static readonly string CameraSettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "OpenFinger",
        "preview_camera.json");

    private Point3D _target = new(0, 0, 0);
    private double _distance = 1.0;
    private double _yaw = 180;
    private double _pitch = 90;

    // 默认视角：yaw 180 / pitch 90 / 距离 1（pitch 90 时不再自动取景）
    private bool _hasSavedCamera = true;
    private bool _dragging;
    private Point _lastMouse;
    private bool _built;

    public PreviewPage()
    {
        InitializeComponent();
        HandViewport.Camera = _camera;
        Loaded += (_, _) => EnsureBuilt();
        SizeChanged += (_, _) => UpdateCamera();

        LoadCameraSettings();

        if (CurlSlider is not null)
        {
            CurlSlider.Value = 0;
        }
    }

    /// <summary>主窗口每帧调用：把实时弯曲量应用到右手手套模型。</summary>
    public void UpdateHand(IReadOnlyList<FingerRuntimeVm>? fingers)
    {
        if (!_built || _rightGlove is null || fingers is null || fingers.Count < 5)
        {
            return;
        }

        // 默认显示驱动张开姿态的"伸直"手型；勾选后才跟随实时弯曲
        if (FollowLiveToggle is null || FollowLiveToggle.IsChecked != true)
        {
            return;
        }

        var now = DateTime.UtcNow;
        if ((now - _lastPoseUtc) < PoseInterval)
        {
            return;
        }

        _lastPoseUtc = now;
        _lastLiveUpdateUtc = now;

        for (var i = 0; i < 5 && i < fingers.Count; i++)
        {
            _liveCurls[i] = (float)Math.Clamp(fingers[i].Bend, 0, 1);
        }

        _rightGlove.ApplyPose(_liveCurls);
        UpdateSkeletons();

        // 滑杆只做显示，避免和实时数据打架
        _suppressSliderEvent = true;
        try
        {
            var average = _liveCurls.Average();
            CurlSlider.Value = average;
            if (CurlText is not null)
            {
                CurlText.Text = $"{average * 100:0}%";
            }
        }
        finally
        {
            _suppressSliderEvent = false;
        }
    }

    private void EnsureBuilt()
    {
        if (_built)
        {
            return;
        }

        _built = true;

        var lights = new Model3DGroup();
        lights.Children.Add(new AmbientLight(Color.FromRgb(0x60, 0x60, 0x60)));
        lights.Children.Add(new DirectionalLight(Color.FromRgb(0xE8, 0xE8, 0xE8), new Vector3D(-0.4, -0.6, -0.7)));
        lights.Children.Add(new DirectionalLight(Color.FromRgb(0x55, 0x55, 0x55), new Vector3D(0.6, -0.2, 0.6)));
        _sceneRoot.Children.Add(lights);

        var loaded = new List<string>();
        var missing = new List<string>();
        string? usedDirectory = null;

        var leftPath = SteamVrGloveAssets.Find(left: true);
        var rightPath = SteamVrGloveAssets.Find(left: false);

        if (leftPath is not null)
        {
            _leftGlove = AddGlove(leftPath, right: false, offsetX: 0.12);
            usedDirectory = Path.GetDirectoryName(leftPath);
            loaded.Add("左");
        }
        else
        {
            missing.Add("左");
        }

        if (rightPath is not null)
        {
            _rightGlove = AddGlove(rightPath, right: true, offsetX: -0.12);
            usedDirectory ??= Path.GetDirectoryName(rightPath);
            loaded.Add("右");
        }
        else
        {
            missing.Add("右");
        }

        if (loaded.Count == 0)
        {
            AddPlaceholderHand(offsetX: 0);
        }

        HandViewport.Children.Add(new ModelVisual3D { Content = _sceneRoot });

        if (CurlSlider is not null)
        {
            CurlSlider.Value = 0;
        }

        if (CurlText is not null)
        {
            CurlText.Text = "0%";
        }

        FitCameraToHands();
        SaveCameraSettings();

        CameraText.Text = DescribeCamera();

        StatusText.Text = loaded.Count > 0
            ? $"已加载 SteamVR vr_glove 模型（{(loaded.Count == 2 ? "双手" : loaded[0] + "手")}）"
              + (missing.Count > 0 ? $"，缺少{string.Join("、", missing)}手模型，已用占位" : string.Empty)
            : "没有找到 SteamVR 的 vr_glove 模型（请确认 SteamVR 已安装），当前显示占位模型。";
    }

    private sealed class SkeletonVisual
    {
        public Model3DGroup Group { get; init; } = new();
        public List<TranslateTransform3D> Transforms { get; } = new();
        public SkinnedGlove? Glove { get; init; }
        public GeometryModel3D? Body { get; init; }
    }

    private void OnSkeletonToggleChanged(object sender, RoutedEventArgs e)
    {
        var visible = SkeletonToggle.IsChecked == true;
        foreach (var skeleton in _skeletons)
        {
            skeleton.Group.Transform = visible ? Transform3D.Identity : new ScaleTransform3D(0, 0, 0);
            // 骨架模式下隐藏蒙皮网格，只看骨骼点
            if (skeleton.Body is not null)
            {
                skeleton.Body.Transform = visible ? new ScaleTransform3D(0, 0, 0) : null;
            }
        }

        if (visible)
        {
            UpdateSkeletons();
        }
    }

    private void UpdateSkeletons()
    {
        foreach (var skeleton in _skeletons)
        {
            if (skeleton.Glove is null)
            {
                continue;
            }

            var world = skeleton.Glove.WorldMatrices;
            for (var bone = 0; bone < world.Count && bone < skeleton.Transforms.Count; bone++)
            {
                var m = world[bone];
                skeleton.Transforms[bone].OffsetX = m[0, 3];
                skeleton.Transforms[bone].OffsetY = m[1, 3];
                skeleton.Transforms[bone].OffsetZ = m[2, 3];
            }
        }
    }

    private void OnSaveScreenshotClick(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Filter = "PNG 图片|*.png",
            FileName = $"openfinger-preview-{DateTime.Now:yyyyMMdd-HHmmss}.png",
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            SavePreviewImage(dialog.FileName);
            StatusText.Text = $"截图已保存：{dialog.FileName}";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"截图保存失败：{ex.Message}";
        }
    }

    private void SavePreviewImage(string path)
    {
        var dpi = 2.0;
        var width = Math.Max(1, (int)(HandHost.ActualWidth * dpi));
        var height = Math.Max(1, (int)(HandHost.ActualHeight * dpi));

        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            context.DrawRectangle(
                new SolidColorBrush(Color.FromRgb(0x12, 0x14, 0x18)),
                null,
                new Rect(0, 0, HandHost.ActualWidth, HandHost.ActualHeight));
            context.DrawRectangle(new VisualBrush(HandHost), null, new Rect(0, 0, HandHost.ActualWidth, HandHost.ActualHeight));
        }

        var bitmap = new RenderTargetBitmap(width, height, 96 * dpi, 96 * dpi, PixelFormats.Pbgra32);
        bitmap.Render(visual);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    private SkinnedGlove AddGlove(string path, bool right, double offsetX)
    {
        var model = GlbLoader.Load(path);
        var glove = new SkinnedGlove(model, BuildMaterial(model), right);

        var group = new Model3DGroup();
        group.Children.Add(glove.GeometryModel);

        var skeleton = BuildSkeletonVisual(glove, glove.GeometryModel);
        skeleton.Group.Transform = new ScaleTransform3D(0, 0, 0);   // 默认隐藏，勾选后再显示
        group.Children.Add(skeleton.Group);
        _skeletons.Add(skeleton);

        // 用张开姿态的基向量把模型摆正：
        // 手掌横向 → 屏幕 X，指尖方向 → 屏幕 Y（朝上），掌背法线 → 屏幕 Z（朝向观察者）
        // 基向量映射：掌心横向 → 屏幕 X，指尖方向 → 屏幕 Y（朝上），掌面法线 → 屏幕 Z（朝观察者）
        // 基向量取模型空间（glove.FrameBasis），和网格坐标一致
        var basis = glove.FrameBasis;

        // 左右手套是镜像资产：如果两只手都用各自的基向量映射，显示结果会互为镜像，
        // 表现为“一只手背朝上、一只手心朝上”。把左手的横向轴取反，两边就显示同一面。
        if (!right)
        {
            var flippedX = new Vector3D(-basis.X.X, -basis.X.Y, -basis.X.Z);
            var flippedZ = Vector3D.CrossProduct(flippedX, basis.Y);
            basis = (flippedX, basis.Y, flippedZ, basis.Wrist);
        }

        // WPF 是行向量约定（p' = p · M），所以基向量要按“列”填，
        // 否则等于做了逆旋转，手指会被转到斜向。
        var basisMatrix = new Matrix3D(
            basis.X.X, basis.Y.X, basis.Z.X, 0,
            basis.X.Y, basis.Y.Y, basis.Z.Y, 0,
            basis.X.Z, basis.Y.Z, basis.Z.Z, 0,
            0, 0, 0, 1);

        var transform = new Transform3DGroup();
        transform.Children.Add(new MatrixTransform3D(basisMatrix));
        // 基向量的 Y 是“骨骼链方向”，实际网格的手指轴是另一个轴，补一次绕 X 的旋转让指尖朝上
        transform.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(1, 0, 0), -90)));
        // 让手背朝向观察者
        transform.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0, 1, 0), 180)));
        // 上一步会把上下颠倒，绕屏幕法线再转 180° 把指尖转回上方
        transform.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0, 0, 1), 180)));


        // 两只手绕原点旋转后腕部位置不同，这里统一把手腕移到同一高度
        var rotated = transform.Transform(basis.Wrist);
        transform.Children.Add(new TranslateTransform3D(
            offsetX - rotated.X,
            -rotated.Y,
            -rotated.Z));
        group.Transform = transform;

        _sceneRoot.Children.Add(group);
        _gloves.Add(glove);
        _gloveTransforms.Add(transform);
        return glove;
    }

    private static SkeletonVisual BuildSkeletonVisual(SkinnedGlove glove, GeometryModel3D body)
    {
        var visual = new SkeletonVisual { Glove = glove, Body = body };
        var colors = new[]
        {
            Color.FromRgb(0xFF, 0x44, 0x44),   // thumb
            Color.FromRgb(0xFF, 0x88, 0x44),   // index
            Color.FromRgb(0x44, 0xFF, 0x44),   // middle
            Color.FromRgb(0x44, 0x88, 0xFF),   // ring
            Color.FromRgb(0xAA, 0x44, 0xFF),   // pinky
        };

        for (var bone = 0; bone < HandPose.BoneCount; bone++)
        {
            var finger = HandPose.FingerOf(bone);
            var color = finger >= 0 ? colors[finger] : Color.FromRgb(0xCC, 0xCC, 0xCC);
            var material = new DiffuseMaterial(new SolidColorBrush(color));
            var mesh = new MeshGeometry3D();
            var size = bone == 1 ? 0.012 : (bone >= 26 ? 0.004 : 0.006);
            AddBox(mesh, 0, -size / 2, 0, size, size, size);

            var translate = new TranslateTransform3D();
            var model = new GeometryModel3D(mesh, material) { Transform = translate };
            visual.Group.Children.Add(model);
            visual.Transforms.Add(translate);
        }

        return visual;
    }

    private static Material BuildMaterial(GlbLoader.GlbModel model)
    {
        var group = new MaterialGroup();
        if (model.BaseColorTexture is ImageSource texture)
        {
            group.Children.Add(new DiffuseMaterial(new ImageBrush(texture) { Stretch = Stretch.Fill }));
        }
        else
        {
            group.Children.Add(new DiffuseMaterial(new SolidColorBrush(model.BaseColorFactor)));
        }

        group.Children.Add(new SpecularMaterial(new SolidColorBrush(Color.FromRgb(0x40, 0x40, 0x40)), 24));
        return group;
    }

    /// <summary>把同一个 curl 应用到双手五指（没有实时数据时的测试入口）。</summary>
    private void ApplyManualPose(float curl)
    {
        var curls = new[] { curl, curl, curl, curl, curl };
        foreach (var glove in _gloves)
        {
            glove.ApplyPose(curls);
        }

        UpdateSkeletons();
    }

    private void OnCurlSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_built || CurlText is null || _suppressSliderEvent)
        {
            return;
        }

        // 有实时数据时滑杆只显示，不让手动值覆盖
        if ((DateTime.UtcNow - _lastLiveUpdateUtc) < LiveDataTimeout)
        {
            return;
        }

        var value = (float)Math.Clamp(e.NewValue, 0, 1);
        CurlText.Text = $"{value * 100:0}%";
        ApplyManualPose(value);
    }

    private void AddPlaceholderHand(double offsetX)
    {
        var group = new Model3DGroup();
        var material = new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(0x5A, 0x8F, 0xD8)));
        for (var finger = 0; finger < 5; finger++)
        {
            var mesh = new MeshGeometry3D();
            AddBox(mesh, -0.03 + (finger * 0.015), 0, 0, 0.006, 0.06, 0.008);
            group.Children.Add(new GeometryModel3D(mesh, material));
        }

        group.Transform = new TranslateTransform3D(offsetX, 0, 0);
        _sceneRoot.Children.Add(group);
    }

    private static void AddBox(MeshGeometry3D mesh, double x, double y, double z, double w, double h, double d)
    {
        var x0 = x - (w / 2);
        var x1 = x + (w / 2);
        var y0 = y;
        var y1 = y + h;
        var z0 = z - (d / 2);
        var z1 = z + (d / 2);

        void Quad(Point3D a, Point3D b, Point3D c, Point3D e, Vector3D n)
        {
            var i = mesh.Positions.Count;
            mesh.Positions.Add(a);
            mesh.Positions.Add(b);
            mesh.Positions.Add(c);
            mesh.Positions.Add(e);
            for (var k = 0; k < 4; k++)
            {
                mesh.Normals.Add(n);
            }

            mesh.TriangleIndices.Add(i);
            mesh.TriangleIndices.Add(i + 1);
            mesh.TriangleIndices.Add(i + 2);
            mesh.TriangleIndices.Add(i);
            mesh.TriangleIndices.Add(i + 2);
            mesh.TriangleIndices.Add(i + 3);
        }

        Quad(new Point3D(x0, y1, z0), new Point3D(x1, y1, z0), new Point3D(x1, y1, z1), new Point3D(x0, y1, z1), new Vector3D(0, 1, 0));
        Quad(new Point3D(x0, y0, z1), new Point3D(x1, y0, z1), new Point3D(x1, y0, z0), new Point3D(x0, y0, z0), new Vector3D(0, -1, 0));
        Quad(new Point3D(x1, y0, z0), new Point3D(x1, y1, z0), new Point3D(x0, y1, z0), new Point3D(x0, y0, z0), new Vector3D(0, 0, -1));
        Quad(new Point3D(x0, y0, z1), new Point3D(x0, y1, z1), new Point3D(x1, y1, z1), new Point3D(x1, y0, z1), new Vector3D(0, 0, 1));
        Quad(new Point3D(x0, y0, z0), new Point3D(x0, y1, z0), new Point3D(x0, y1, z1), new Point3D(x0, y0, z1), new Vector3D(-1, 0, 0));
        Quad(new Point3D(x1, y0, z1), new Point3D(x1, y1, z1), new Point3D(x1, y1, z0), new Point3D(x1, y0, z0), new Vector3D(1, 0, 0));
    }

    private void FitCameraToHands()
    {
        var bounds = Rect3D.Empty;

        for (var i = 0; i < _gloves.Count; i++)
        {
            var local = _gloves[i].FitBounds;
            if (local.IsEmpty)
            {
                continue;
            }

            var transform = i < _gloveTransforms.Count ? _gloveTransforms[i] : Transform3D.Identity;

            // 把局部包围盒的 8 个角变换到世界空间
            for (var corner = 0; corner < 8; corner++)
            {
                var point = new Point3D(
                    local.X + (((corner & 1) == 0) ? 0 : local.SizeX),
                    local.Y + (((corner & 2) == 0) ? 0 : local.SizeY),
                    local.Z + (((corner & 4) == 0) ? 0 : local.SizeZ));
                bounds.Union(transform.Transform(point));
            }
        }

        if (bounds.IsEmpty)
        {
            return;
        }

        _target = new Point3D(
            bounds.X + (bounds.SizeX / 2),
            bounds.Y + (bounds.SizeY / 2),
            bounds.Z + (bounds.SizeZ / 2));

        var radius = Math.Max(bounds.SizeX, Math.Max(bounds.SizeY, bounds.SizeZ)) / 2;
        if (!_hasSavedCamera)
        {
            _distance = Math.Max(0.15, radius / Math.Tan(Math.PI * _camera.FieldOfView / 360.0) * 1.5);
        }

        UpdateCamera();
    }

    private void UpdateCamera()
    {
        var yaw = _yaw * Math.PI / 180.0;
        // pitch = 90 时视线与 up 平行，视图矩阵会退化，限制到 89.9
        var pitch = Math.Clamp(_pitch, -89.9, 89.9) * Math.PI / 180.0;
        var position = new Point3D(
            _target.X + (_distance * Math.Cos(pitch) * Math.Sin(yaw)),
            _target.Y + (_distance * Math.Sin(pitch)),
            _target.Z + (_distance * Math.Cos(pitch) * Math.Cos(yaw)));

        _camera.Position = position;
        _camera.LookDirection = _target - position;
    }

    private void OnHandMouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        _dragging = true;
        _lastMouse = e.GetPosition(HandHost);
        HandHost.CaptureMouse();
    }

    private void OnHandMouseUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        _dragging = false;
        HandHost.ReleaseMouseCapture();
        SaveCameraSettings();
    }

    private string DescribeCamera()
        => $"视角 yaw {_yaw:0.#}° / pitch {_pitch:0.#}° / 距离 {_distance:0.###}";

    private void UpdateCameraText()
    {
        if (CameraText is not null)
        {
            CameraText.Text = DescribeCamera();
        }
    }

    private void LoadCameraSettings()
    {
        try
        {
            if (!File.Exists(CameraSettingsPath))
            {
                return;
            }

            var root = System.Text.Json.JsonDocument.Parse(File.ReadAllText(CameraSettingsPath)).RootElement;
            if (root.TryGetProperty("yaw", out var yaw))
            {
                _yaw = yaw.GetDouble();
            }
            _hasSavedCamera = true;

            if (root.TryGetProperty("pitch", out var pitch))
            {
                _pitch = pitch.GetDouble();
            }

            if (root.TryGetProperty("distance", out var distance) && distance.GetDouble() > 0)
            {
                _distance = distance.GetDouble();
            }
        }
        catch
        {
            // 配置损坏时使用默认视角
        }
    }

    private void SaveCameraSettings()
    {
        try
        {
            var directory = Path.GetDirectoryName(CameraSettingsPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var invariant = System.Globalization.CultureInfo.InvariantCulture;
            var json = "{" + Environment.NewLine
                + "  \"yaw\": " + _yaw.ToString("0.###", invariant) + "," + Environment.NewLine
                + "  \"pitch\": " + _pitch.ToString("0.###", invariant) + "," + Environment.NewLine
                + "  \"distance\": " + _distance.ToString("0.####", invariant) + Environment.NewLine
                + "}" + Environment.NewLine;
            File.WriteAllText(CameraSettingsPath, json);
        }
        catch
        {
        }
    }

    private void OnHandMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_dragging)
        {
            return;
        }

        var now = e.GetPosition(HandHost);
        _yaw += (now.X - _lastMouse.X) * 0.4;
        _pitch = Math.Clamp(_pitch - ((now.Y - _lastMouse.Y) * 0.4), -85, 85);
        _lastMouse = now;
        UpdateCamera();
        UpdateCameraText();
    }

    private void OnHandMouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
    {
        _distance = Math.Clamp(_distance * (e.Delta > 0 ? 0.9 : 1.1), 0.05, 5.0);
        UpdateCamera();
        UpdateCameraText();
        SaveCameraSettings();
    }
}
