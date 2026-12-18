"""Run the production native bridge against the camera panel of pianoCV's pinned example."""
import argparse
from array import array
import ctypes as c
from pathlib import Path
import subprocess
import sys
import time

project = Path(__file__).resolve().parents[2]
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('example', type=Path, help='upstream .github/readme/keynet-steps.png')
args = parser.parse_args()
lib = c.CDLL(str(project / 'Assets/Plugins/macOS/libjam_keynet.dylib'))
fp = c.POINTER(c.c_float)
lib.jam_keynet_open.argtypes = [c.c_void_p, c.c_int, c.c_char_p, c.c_int]
lib.jam_keynet_open.restype = c.c_void_p
lib.jam_keynet_close.argtypes = [c.c_void_p]
lib.jam_keynet_run.argtypes = [c.c_void_p, fp, c.c_int, c.c_int, fp, c.c_int, fp, c.c_char_p, c.c_int]
lib.jam_keynet_run.restype = c.c_int
model = (project / 'Assets/Resources/KeyNetModel.bytes').read_bytes()
error = c.create_string_buffer(1024)
net = lib.jam_keynet_open(model, len(model), error, len(error))
if not net:
    sys.exit(error.value.decode())

def run(width, height):
    rgb = subprocess.check_output(['ffmpeg', '-v', 'error', '-i', str(args.example),
        '-vf', f'crop=620:386:29:82,scale={width}:{height}:flags=bilinear',
        '-f', 'rawvideo', '-pix_fmt', 'rgb24', '-frames:v', '1', 'pipe:1'])
    means, stds = (.485, .456, .406), (.229, .224, .225)
    tensor = array('f')
    for channel in range(3):
        tensor.extend((value / 255.0 - means[channel]) / stds[channel] for value in rgb[channel::3])
    plane = (height // 2) * (width // 2)
    heat = (c.c_float * (12 * plane))()
    presence = c.c_float()
    start = time.monotonic()
    ok = lib.jam_keynet_run(net, (c.c_float * len(tensor)).from_buffer(tensor), width, height,
                            heat, len(heat), c.byref(presence), error, len(error))
    if not ok: sys.exit(error.value.decode())
    scores = [max(heat[i*plane:(i+1)*plane]) for i in range(4)]
    print(f'{width}x{height}, presence={presence.value:.5f}, corner heat maxima={scores}, {time.monotonic()-start:.3f}s')
    if not all(score > .1 for score in scores) or presence.value < .5:
        sys.exit('Expected a confident keyboard in the pinned image.')

try:
    run(256, 256)
    run(768, 160)
finally:
    lib.jam_keynet_close(net)
