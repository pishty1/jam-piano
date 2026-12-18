"""Export the pinned BIPED TEED detector for the on-device Jam Piano edge preview."""
import argparse
import hashlib
import sys
from pathlib import Path
import torch

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('teed',type=Path,help='xavysp/TEED checkout at 40fa4b1391dc6424f88989d0ca75d5b592c8681d')
    parser.add_argument('output',type=Path)
    args=parser.parse_args()
    sys.path.insert(0,str(args.teed.resolve()))
    from ted import TED
    weights=args.teed/'checkpoints/BIPED/5/5_model.pth'
    if hashlib.sha256(weights.read_bytes()).hexdigest()!='0322caf70f588355aaaf59c2bf5872b21a4b7e9f679971a7a3bb1f69b56a01ba':
        raise ValueError('Unexpected TEED checkpoint')
    class Preview(torch.nn.Module):
        def __init__(self):
            super().__init__()
            self.net=TED()
            self.net.load_state_dict(torch.load(weights,map_location='cpu',weights_only=True))
            self.register_buffer('mean',torch.tensor([104.007,116.669,122.679]).reshape(1,3,1,1))
        def forward(self,rgba):
            # Unity textures are bottom-up. The official checkpoint expects top-down BGR.
            bgr=rgba.flip([0])[:,:,[2,1,0]].permute(2,0,1)[None].float()-self.mean
            edge=self.net(bgr)[-1][0,0].sigmoid()
            # Same fixed contrast range as the comparison gallery.
            return ((edge-.44)/.56).clamp(0,1).mul(255).round().to(torch.uint8).flip([0])
    with torch.inference_mode():
        torch.onnx.export(Preview().eval(),(torch.zeros(384,512,4,dtype=torch.uint8),),str(args.output),
                          input_names=['rgba'],output_names=['edges'],opset_version=17,dynamo=False)
if __name__=='__main__':main()
