# KeyNet inference

Jam Piano bundles pianoCV KeyNet and runs it with the ONNX Runtime CPU provider. The camera frame and the model stay on the device. The upstream Rust layout code prepares top-down, normalized planar RGB. The C bridge returns the model’s twelve landmark heatmaps and its keyboard-presence score. KeyNetInference.LoadModel loads the Unity resource on the main thread. Call KeyNetInference.RunPrepared on the scan worker.

## Rebuild

Run `Native/Onnx/build.sh` from macOS with Xcode command line tools and Unity’s Android NDK. Set `ANDROID_NDK_ROOT` to select an alternate NDK installation. The script verifies each source package using its pinned SHA-256 digest and rebuilds the Apple Silicon and Android arm64 plugins. The distributed Mac runtime requires macOS 13.4 or later.

## Verify

Run the following commands from the quest-piano directory on an Apple Silicon Mac with Python 3 and ffmpeg. The example uses the original camera panel from the upstream project’s synthetic keyboard illustration.

```sh
curl -fLsS -o /tmp/pianocv-keynet-steps.png https://raw.githubusercontent.com/matheusfillipe/pianoCV/b7a75edb399e3083c75b00dccf73c03dea4f5853/.github/readme/keynet-steps.png
python3 Native/Onnx/check.py /tmp/pianocv-keynet-steps.png
```

Bundled license texts and credits are in Assets/StreamingAssets/KeyNetLicenses.
