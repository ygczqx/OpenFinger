using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using OpenFinger.Control.Preview;
using Color = System.Windows.Media.Color;

namespace OpenFinger.Control.Pages;

/// <summary>
/// 预览页：加载 SteamVR 自带的 vr_glove 手套模型（slim 版）做双手渲染。
/// 模型不随包分发，运行时从本地 SteamVR 目录读取；找不到时退回占位模型。
/// </summary>
public partial class PreviewPage : UserControl
{
    private readonly Model3DGroup _sceneRoot = new();
    private readonly PerspectiveCamera _camera = new()
    {
        FieldOfView = 30,
        UpDirection = new Vector3D(0, 1, 0),
    };

    private Point3D _target = new(0, 0, 0);
    private double _distance = 0.6;
    private double _yaw = -25;
    private double _pitch = 12;

    private bool _dragging;
    private Point _lastMouse;
    private bool _built;

    public PreviewPage()
    {
        InitializeComponent();
        HandViewport.Camera = _camera;
        Loaded += (_, _) => EnsureBuilt();
        SizeChanged += (_, _) => UpdateCamera();
    }

    /// <summary>保留接口：后续把实时 curl/splay 接到骨骼上时使用。</summary>
    public void UpdateHand(IReadOnlyList<FingerRuntimeVm>? fingers)
    {
        _ = fingers;
    }

    private void EnsureBuilt()
    {
        if (_built)
        {
            return;
        }

        _built = true;

        var lights = new Model3DGroup();
        lights.Children.Add(new AmbientLight(Color.FromRgb(0x55, 0x55, 0x55)));
        lights.Children.Add(new DirectionalLight(Color.FromRgb(0xE0, 0xE0, 0xE0), new Vector3D(-0.4, -0.7, -0.6)));
        lights.Children.Add(new DirectionalLight(Color.FromRgb(0x60, 0x60, 0x60), new Vector3D(0.6, -0.2, 0.5)));
        _sceneRoot.Children.Add(lights);

        var loaded = new List<string>();
        var missing = new List<string>();
        string? usedDirectory = null;

        var leftPath = SteamVrGloveAssets.Find(left: true);
        var rightPath = SteamVrGloveAssets.Find(left: false);

        if (leftPath is not null)
        {
            AddHand(leftPath, offsetX: -0.075);
            usedDirectory = Path.GetDirectoryName(leftPath);
            loaded.Add("左");
        }
        else
        {
            missing.Add("左");
        }

        if (rightPath is not null)
        {
            AddHand(rightPath, offsetX: 0.075);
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

        FitCameraToHands();

        StatusText.Text = loaded.Count > 0
            ? $"已加载 SteamVR vr_glove 模型（{(loaded.Count == 2 ? "双手" : loaded[0] + "手")}）"
              + (missing.Count > 0 ? $"，缺少{string.Join("、", missing)}手模型，已用占位" : string.Empty)
              + $"\n{usedDirectory}"
            : "没有找到 SteamVR 的 vr_glove 模型（请确认 SteamVR 已安装），当前显示占位模型。";
    }

    private void AddHand(string path, double offsetX)
    {
        var model = GlbLoader.Load(path);
        var mesh = new MeshGeometry3D
        {
            Positions = model.Positions,
            Normals = model.Normals,
            TextureCoordinates = model.TextureCoordinates,
            TriangleIndices = model.Indices,
        };

        var geometry = new GeometryModel3D(mesh, BuildMaterial(model));
        var group = new Model3DGroup();
        group.Children.Add(geometry);
        group.Transform = new TranslateTransform3D(offsetX, 0, 0);

        _sceneRoot.Children.Add(group);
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

        group.Children.Add(new SpecularMaterial(new SolidColorBrush(Color.FromRgb(0x50, 0x50, 0x50)), 28));
        return group;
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
        foreach (var child in _sceneRoot.Children)
        {
            if (child is not Model3DGroup group)
            {
                continue;
            }

            var groupTransform = group.Transform;
            foreach (var model in group.Children)
            {
                if (model is not GeometryModel3D { Geometry: MeshGeometry3D mesh } geometry)
                {
                    continue;
                }

                var modelTransform = geometry.Transform;
                foreach (var p in mesh.Positions)
                {
                    var point = modelTransform is null ? p : modelTransform.Transform(p);
                    bounds.Union(groupTransform is null ? point : groupTransform.Transform(point));
                }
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
        _distance = Math.Max(0.2, radius / Math.Tan(Math.PI * _camera.FieldOfView / 360.0) * 1.6);
        UpdateCamera();
    }

    private void UpdateCamera()
    {
        var yaw = _yaw * Math.PI / 180.0;
        var pitch = _pitch * Math.PI / 180.0;
        var position = new Point3D(
            _target.X + (_distance * Math.Cos(pitch) * Math.Sin(yaw)),
            _target.Y + (_distance * Math.Sin(pitch)),
            _target.Z + (_distance * Math.Cos(pitch) * Math.Cos(yaw)));

        _camera.Position = position;
        _camera.LookDirection = _target - position;
    }

    private void OnHandMouseDown(object sender, MouseButtonEventArgs e)
    {
        _dragging = true;
        _lastMouse = e.GetPosition(HandHost);
        HandHost.CaptureMouse();
    }

    private void OnHandMouseUp(object sender, MouseButtonEventArgs e)
    {
        _dragging = false;
        HandHost.ReleaseMouseCapture();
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
    }

    private void OnHandMouseWheel(object sender, MouseWheelEventArgs e)
    {
        _distance = Math.Clamp(_distance * (e.Delta > 0 ? 0.9 : 1.1), 0.05, 5.0);
        UpdateCamera();
    }
}
