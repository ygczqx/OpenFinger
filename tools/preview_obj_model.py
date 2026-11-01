"""Render the user's right-hand OBJ in the preview page (static mesh, WPF 3D)."""
from pathlib import Path
import shutil

ROOT = Path(__file__).resolve().parents[1]
CTL = ROOT / "src" / "OpenFinger.Control"
ASSETS = CTL / "Assets"
ASSETS.mkdir(exist_ok=True)

src = ROOT / "src" / "右手.obj"
dst = ASSETS / "hand.obj"
if src.exists():
    shutil.copy2(src, dst)
    print(f"copied model -> {dst.relative_to(ROOT)}")
elif not dst.exists():
    raise SystemExit("两者都不存在: src/右手.obj")

# 1) csproj: embed the model
csproj = CTL / "OpenFinger.Control.csproj"
t = csproj.read_text(encoding="utf-8")
if "Assets\\hand.obj" not in t and "Assets/hand.obj" not in t:
    anchor = "</Project>"
    block = '''  <ItemGroup>
    <EmbeddedResource Include="Assets\\hand.obj" />
  </ItemGroup>

</Project>'''
    t = t.replace(anchor, block, 1)
    csproj.write_text(t, encoding="utf-8")
    print("patched: csproj EmbeddedResource hand.obj")

# 2) page code-behind: load the OBJ into a Model3D
p = CTL / "Pages" / "PreviewPage.xaml.cs"
t = p.read_text(encoding="utf-8")

# 替换 BuildHand 里的方块手：改为加载 OBJ
old_build = t[t.index("    private void BuildHand()"):t.index("    private void BuildFinger(")]
new_build = '''    private void BuildHand()
    {
        if (TryFindResource("BrushPrimary") is Brush primary)
        {
            _fingerMaterial = new DiffuseMaterial(primary);
        }

        if (TryFindResource("BrushPanelAlt") is Brush panel)
        {
            _palmMaterial = new DiffuseMaterial(panel);
        }

        var hand = new Model3DGroup();

        // 优先使用项目内的右手 OBJ 模型；取不到时回退到方块手。
        var model = TryLoadObjModel("OpenFinger.Control.Assets.hand.obj");
        if (model is not null)
        {
            var scale = new ScaleTransform3D(9.5, 9.5, 9.5);
            var toYUp = new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(1, 0, 0), -90));
            model.Transform = new Transform3DGroup { Children = { scale, toYUp } };
            hand.Children.Add(model);
        }
        else
        {
            hand.Children.Add(Box(PalmWidth, PalmHeight, PalmDepth, _palmMaterial, new Vector3D(0, 0, 0)));
            _jointRotations.Clear();
            for (var i = 0; i < 5; i++)
            {
                BuildFinger(hand, i);
            }
        }

        HandModel.Children.Clear();
        HandModel.Children.Add(hand);
    }

    /// <summary>
    /// 极简 OBJ 解析：只处理 v / f，支持三角面与四边形面，忽略纹理与法线。
    /// </summary>
    private static GeometryModel3D? TryLoadObjModel(string resourceName)
    {
        try
        {
            using var stream = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName);
            if (stream is null)
            {
                return null;
            }

            using var reader = new System.IO.StreamReader(stream);
            var positions = new Point3DCollection();
            var indices = new System.Collections.Generic.List<int>();

            string? line;
            while ((line = reader.ReadLine()) is not null)
            {
                if (line.Length == 0)
                {
                    continue;
                }

                if (line[0] == 'v' && line.Length > 1 && line[1] == ' ')
                {
                    var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length >= 4
                        && double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var x)
                        && double.TryParse(parts[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var y)
                        && double.TryParse(parts[3], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var z))
                    {
                        positions.Add(new Point3D(x, y, z));
                    }
                }
                else if (line[0] == 'f' && line.Length > 1 && line[1] == ' ')
                {
                    var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length < 4)
                    {
                        continue;
                    }

                    var face = new System.Collections.Generic.List<int>();
                    for (var i = 1; i < parts.Length; i++)
                    {
                        var token = parts[i].Split('/')[0];
                        if (int.TryParse(token, out var index) && index > 0 && index <= positions.Count)
                        {
                            face.Add(index - 1);
                        }
                    }

                    for (var i = 2; i < face.Count; i++)
                    {
                        indices.Add(face[0]);
                        indices.Add(face[i - 1]);
                        indices.Add(face[i]);
                    }
                }
            }

            if (positions.Count == 0 || indices.Count == 0)
            {
                return null;
            }

            var mesh = new MeshGeometry3D
            {
                Positions = positions,
                TriangleIndices = new Int32Collection(indices),
            };
            mesh.Freeze();

            var material = new DiffuseMaterial(new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x5A, 0x8F, 0xD8)));
            return new GeometryModel3D(mesh, material);
        }
        catch
        {
            return null;
        }
    }

'''
t = t.replace(old_build, new_build, 1)

# 没有骨骼时 UpdateHand 不再旋转关节（保持模型静态）
old_update = t[t.index("    public void UpdateHand("):t.index("    private static GeometryModel3D Box(")]
new_update = '''    public void UpdateHand(IReadOnlyList<FingerRuntimeVm>? fingers)
    {
        // 当前用的是无骨骼的静态手模：姿态预览不弯曲手指，
        // 但保留接口便于以后接入带骨骼的模型。
        _ = fingers;
    }

'''
t = t.replace(old_update, new_update, 1)
p.write_text(t, encoding="utf-8")
print("patched: PreviewPage loads hand.obj")
