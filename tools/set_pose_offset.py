import json, os, pathlib, sys
cfg = pathlib.Path(os.path.expandvars(r"%LOCALAPPDATA%\OpenFinger\openfinger_control.json"))
data = json.loads(cfg.read_text(encoding="utf-8"))
right = data.setdefault("pose_offsets", {}).setdefault("right", {})
right["position_x"] = float(sys.argv[4]) if len(sys.argv) > 4 else 0.0
right["position_y"] = float(sys.argv[5]) if len(sys.argv) > 5 else 0.0
right["position_z"] = float(sys.argv[6]) if len(sys.argv) > 6 else 0.0
right["rotation_pitch"] = float(sys.argv[1])
right["rotation_yaw"] = float(sys.argv[2])
right["rotation_roll"] = float(sys.argv[3])
cfg.write_text(json.dumps(data, ensure_ascii=False, indent=2), encoding="utf-8")
print("右手偏移: pitch=%g yaw=%g roll=%g  pos=(%g, %g, %g)" % (
    right["rotation_pitch"], right["rotation_yaw"], right["rotation_roll"],
    right["position_x"], right["position_y"], right["position_z"]))
