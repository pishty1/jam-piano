// Run against a rectified stereo pair from the 88-key photo replay. The host rig
// supplies 1280x960 bottom-up RGBA files; discovery and mesh fitting are production code.
using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using UnityEngine;

class TrainingHandoffCheck
{
    const int Width=1280, Height=960;
    public static void Main(string[] paths)
    {
        if(paths.Length!=2)throw new ArgumentException("Expected left and right replay .rgba files");
        typeof(KeyNetInference).GetField("resource",BindingFlags.Static|BindingFlags.NonPublic)
            .SetValue(null,File.ReadAllBytes("Assets/Resources/KeyNetModel.bytes"));
        var images=new Color32[2][];
        for(int eye=0;eye<2;eye++)
        {
            var raw=File.ReadAllBytes(paths[eye]);
            if(raw.Length!=Width*Height*4)throw new InvalidDataException(paths[eye]);
            images[eye]=new Color32[Width*Height];
            var pin=GCHandle.Alloc(images[eye],GCHandleType.Pinned);
            try{Marshal.Copy(raw,0,pin.AddrOfPinnedObject(),raw.Length);}finally{pin.Free();}
        }
        using var scan=new AutoPianoScan();
        var measure=typeof(AutoPianoScan).GetMethod("Examine",BindingFlags.Instance|BindingFlags.NonPublic);
        for(int step=0;step<32;step++)
        {
            int eye=step%2;
            Vector3 forward=new Vector3(0,-.65f,.953f).normalized;
            double seconds=.125*step;
            var view=new PianoCameraView(Width,Height,new DateTime(2026,1,1).AddSeconds(seconds),
                new Vector3(eye==0?-.045f:.045f,.65f,-.88f),Vector3.right,Vector3.Cross(forward,Vector3.right),
                forward,new Vector2(-.7f,-.525f),new Vector2(.7f,.525f));
            var seed=measure.Invoke(scan,new object[]{eye,new PianoCameraFrame(images[eye],view),seconds});
            var map=(PianoSegmenter.Result)seed.GetType().GetField("Map").GetValue(seed);
            if(map==null)continue;
            var placement=(PianoSweep.Placement)seed.GetType().GetField("Placement").GetValue(seed);
            if(step<2 || placement.WhiteCount!=52 || map.Keys.Length!=88 || map.Keys[0].Midi!=21 ||
                !map.HasImageEvidence || !PianoKeySurface.CheckMap(map,placement.Corners))
                throw new Exception("Invalid map handed to the live fitter");
            Console.WriteLine($"Automatic scan handed off 88 key surfaces after {step+1} camera observations.");
            return;
        }
        throw new Exception("Stereo acquisition did not hand off a numbered keyboard");
    }
}
