from pathlib import Path
p = Path("src/OpenFinger.Control/Pages/PreviewPage.xaml.cs")
t = p.read_text(encoding="utf-8")

# 字段
t = t.replace("    private readonly List<RotateTransform3D> _jointRotations = new();\n",
"""    private readonly List<RotateTransform3D> _jointRotations = new();
    private OpenFinger.Control.Core.HandModel3D? _skinnedHand;
""", 1)

# 优先加载带骨骼的 FBX
old = """        var hand = new Model3DGroup();

        var model = TryLoadObjModel("OpenFinger.Control.Assets.hand.obj");
        if (model is not null)
        {"""
new = """        var hand = new Model3DGroup();

        // 优先：带骨骼的 FBX（可逐指弯曲）
        try
        {
            using var fbx = System.Reflection.Assembly.GetExecutingAssembly()
                .GetManifestResourceStream("OpenFinger.Control.Assets.hand.fbx");
            if (fbx is not null)
            {
                _skinnedHand = OpenFinger.Control.Core.HandModel3D.TryLoad(fbx, _fingerMaterial);
            }
        }
        catch
        {
            _skinnedHand = null;
        }

        if (_skinnedHand is not null)
        {
            // FBX 来自 Blender：Z 轴向上 → 转成 Y 轴向上并放大
            var scale = new ScaleTransform3D(9.5, 9.5, 9.5);
            var toYUp = new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(1, 0, 0), -90));
            _skinnedHand.Model.Transform = new Transform3DGroup { Children = { scale, toYUp } };
            hand.Children.Add(_skinnedHand.Model);
            HandModel.Children.Clear();
            HandModel.Children.Add(hand);
            return;
        }

        var model = TryLoadObjModel("OpenFinger.Control.Assets.hand.obj");
        if (model is not null)
        {"""
if t.count(old) != 1:
    raise SystemExit("build anchor count=" + str(t.count(old)))
t = t.replace(old, new, 1)

# UpdateHand：真正驱动蒙皮
old2 = """    public void UpdateHand(IReadOnlyList<FingerRuntimeVm>? fingers)
    {
        _ = fingers;
    }"""
new2 = """    public void UpdateHand(IReadOnlyList<FingerRuntimeVm>? fingers)
    {
        if (_skinnedHand is null || fingers is null || fingers.Count < 5)
        {
            return;
        }

        try
        {
            _skinnedHand.ApplyBends(new[]
            {
                fingers[0].Bend, fingers[1].Bend, fingers[2].Bend, fingers[3].Bend, fingers[4].Bend,
            });
        }
        catch
        {
            // 蒙皮出错不应影响界面
        }
    }"""
if t.count(old2) != 1:
    raise SystemExit("update anchor count=" + str(t.count(old2)))
t = t.replace(old2, new2, 1)
p.write_text(t, encoding="utf-8")
print("patched: PreviewPage uses skinned HandModel3D")
