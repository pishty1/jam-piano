using System;
using UnityEngine;

class PlayedCorrectionCheck
{
    private static void Require(bool value, string reason) { if (!value) throw new Exception(reason); }

    private static void Main()
    {
        var board = new[] { Vector3.zero, Vector3.right*1.222f, new Vector3(1.222f,0,.146f), Vector3.forward*.146f };
        var map = PianoSegmenter.Layout(52,21);
        foreach (var note in new[] {21, 22, 60, 61, 107, 108})
        {
            var target = map.Keys[note-21];
            var lip = target.Polygon[0];
            Require(PianoPlayedCorrection.TryApply(map, board, note, .14f, .16f, out var fixedMap, out int low, out int high),
                "Clear local motion refused for note " + note);
            var adjusted = fixedMap.Keys[note-21];
            Require(target.Polygon[0] == lip && Mathf.Abs((adjusted.Polygon[0].x-lip.x)*52f-.14f)<.0001f,
                "Correction failed to update the observed lip or mutated the source");
            Require(low <= note && high >= note && low >= note-4 && high <= note+4, "Changed range extends outside the neighbours");
            for (int i=0;i<map.Keys.Length;i++)
            {
                var k=fixedMap.Keys[i];
                Require(k.Midi==map.Keys[i].Midi && k.IsBlack==map.Keys[i].IsBlack,"Key identity changed");
                for (int j=0;j<k.Polygon.Length;j++)
                    if(k.Midi<low || k.Midi>high || k.Polygon[j].y>=1f)
                        Require(k.Polygon[j]==map.Keys[i].Polygon[j],"Unobserved geometry changed");
            }
            var whites=Array.FindAll(fixedMap.Keys,k=>!k.IsBlack);
            for(int i=1;i<whites.Length;i++)
                Require(whites[i-1].Polygon[1]==whites[i].Polygon[0],"Crack between white key fronts");
        }
        Require(!PianoPlayedCorrection.TryApply(map,board,60,float.NaN,0,out _,out _,out _),"NaN correction accepted");
        Require(!PianoPlayedCorrection.TryApply(map,board,60,.001f,-.001f,out _,out _,out _),"Negligible motion changed the map");
        Console.WriteLine("Local played-note corrections preserve shared edges, note identities, and unchanged keys through the end keys.");
    }
}
