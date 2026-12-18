using System;
using System.Collections.Generic;
using UnityEngine;

// Convert the fitted image outlines to the same normalized world plane used for rendering and picking.
public static class KeyNetKeyMap
{
    internal struct Board
    {
        public Vector3 Origin, Across, Depth, Normal;

        public Vector2 UV(Vector3 world)
        {
            return Axes(world-Origin);
        }

        public Vector2 Axes(Vector3 delta)
        {
            float aa=Across.sqrMagnitude, dd=Depth.sqrMagnitude, ad=Vector3.Dot(Across,Depth);
            float da=Vector3.Dot(delta,Across), dz=Vector3.Dot(delta,Depth);
            float det=aa*dd-ad*ad;
            return new Vector2((da*dd-dz*ad)/det,(dz*aa-da*ad)/det);
        }

        public bool TryPoint(PianoCameraFrame frame, Vector2 pixel, float height, out Vector2 uv)
            => TryPoint(frame.View,pixel,height,out uv);

        public bool TryPoint(PianoCameraView view, Vector2 pixel, float height, out Vector2 uv)
        {
            uv = default;
            if (!view.Contains(pixel)) return false;
            var ray = view.RayAt(pixel);
            float denominator = Vector3.Dot(ray.direction, Normal);
            if (denominator >= -.06f) return false;
            float distance = (height - Vector3.Dot(view.Origin - Origin, Normal)) / denominator;
            if (!(distance > .04f && distance < 3.5f)) return false;
            uv = UV(ray.GetPoint(distance));
            return uv.x >= -.1f && uv.x <= 1.1f && uv.y >= -.25f && uv.y <= 1.25f;
        }
    }

    internal struct Black
    {
        // Tip points and independent rear x positions preserve taper and skew from the camera fit.
        public Vector2 Low, High;
        public float BackLow, BackHigh;
        public float BackLowY, BackHighY;
        public Vector2 RearLow => new Vector2(BackLow,BackLowY>0?BackLowY:1);
        public Vector2 RearHigh => new Vector2(BackHigh,BackHighY>0?BackHighY:1);

        public Black(Vector2[] polygon)
        {
            Low = polygon[0]; High = polygon[1]; BackHigh = polygon[2].x; BackLow = polygon[3].x;
            BackHighY = polygon[2].y; BackLowY = polygon[3].y;
        }

        public Vector2[] Polygon() => new[] { Low, High, RearHigh, RearLow };

        public bool Fits(float[] front, float[] back, int s)
        {
            float seam = Mathf.Lerp(front[s], back[s], Low.y);
            float seamHigh = Mathf.Lerp(front[s], back[s], High.y);
            float loLimit = .5f*(seam + Mathf.Lerp(front[s-1],back[s-1],Low.y));
            float hiLimit = .5f*(seamHigh + Mathf.Lerp(front[s+1],back[s+1],High.y));
            float pitch = 1f/(front.Length - 1);
            return Low.y > .10f && Low.y < .84f && High.y > .10f && High.y < .84f &&
                Mathf.Abs(Low.y - High.y) < .12f && Low.x > loLimit && Low.x < seam &&
                High.x > seamHigh && High.x < hiLimit && High.x-Low.x > .24f*pitch &&
                BackLow > .5f*(back[s-1]+back[s]) && BackLow < back[s] &&
                BackHigh > back[s] && BackHigh < .5f*(back[s]+back[s+1]) && BackHigh-BackLow > .24f*pitch;
        }

        // Where the extrapolated white seam meets the black front edge shared by its two neighbours.
        public Vector2 Cut(Vector2 front, Vector2 back)
        {
            Vector2 edge = High - Low;
            float slope = (back.x-front.x)/(back.y-front.y);
            float t = (front.x + slope*(Low.y-front.y) - Low.x) / (edge.x - slope*edge.y);
            // Even when the fitted seam is displaced relative to this independent
            // black measurement, both neighbouring whites must retain a real notch.
            return Low + Mathf.Clamp(t,.035f,.965f)*edge;
        }
    }

    internal static Vector2[] WhiteOutline(int i,float[] front,float[] back,Black? left,Black? right,
        float[] frontY=null,float[] backY=null)
    {
        Vector2 frontLow=new Vector2(front[i],frontY?[i]??0),frontHigh=new Vector2(front[i+1],frontY?[i+1]??0);
        Vector2 backLow=new Vector2(back[i],backY?[i]??1),backHigh=new Vector2(back[i+1],backY?[i+1]??1);
        var p = new List<Vector2>(8) { frontLow,frontHigh };
        if (right.HasValue)
        {
            Black b = right.Value;
            p.Add(b.Cut(frontHigh,backHigh)); p.Add(b.Low); p.Add(b.RearLow);
        }
        else p.Add(backHigh);
        if (left.HasValue)
        {
            Black b = left.Value;
            p.Add(b.RearHigh); p.Add(b.High); p.Add(b.Cut(frontLow,backLow));
        }
        else p.Add(backLow);
        return p.ToArray();
    }

    public static PianoSegmenter.Result Build(PianoSweep.Placement placement, PianoCameraFrame frame, KeyNetLayout.Result detection)
    {
        if (placement == null) throw new ArgumentNullException(nameof(placement));
        int count = placement.WhiteCount;
        var ideal = PianoSegmenter.Layout(count, placement.Lowest);
        if (ideal.Keys.Length == 0 || frame == null || placement.Corners == null || placement.Corners.Length != 4) return ideal;
        var c = placement.Corners;
        var board = new Board { Origin = c[0], Across = c[1]-c[0], Depth = c[3]-c[0] };
        board.Normal = Vector3.Cross(board.Depth, board.Across).normalized;
        if (board.Across.sqrMagnitude < .001f || board.Depth.sqrMagnitude < .001f || board.Normal.sqrMagnitude < .9f) return ideal;
        var pixels = new Vector3[4];
        for (int i=0; i<4; ++i) pixels[i] = frame.View.HomogeneousPixel(c[i]);
        // Detect can sample cropped boards. Samples outside the lens are marked unavailable.
        var map = PianoSegmenter.DetectTracked(frame.Pixels, frame.Width, frame.Height, pixels, count, placement.Lowest, out var cannySeams);
        float height = Vector3.Dot(frame.Origin - board.Origin, board.Normal);
        PianoSegmenter.CorrectBlackParallax(map, board.UV(frame.Origin), height, PianoOverlay.BlackHeight);
        bool matched = detection != null && detection.Fresh && detection.Confidence >= .45f &&
            detection.WhiteKeys == count && detection.LowestPitchClass == placement.Lowest % 12 &&
            detection.Keys != null && detection.Keys.Length == map.Keys.Length;
        bool hasPeaks = detection != null && detection.Presence >= .6f;
        if (!matched && !hasPeaks) return map;

        var front = new float[count+1];
        var back = new float[count+1];
        var whites = new PianoSegmenter.Key[count];
        var blackKeys = new PianoSegmenter.Key[count+1];
        var shapes = new Black[count+1];
        var modelFrontSum = new float[count+1];
        var modelFrontN = new int[count+1];
        var modelBackSum = new float[count+1];
        var modelBackN = new int[count+1];
        int w = 0;
        for (int k = 0; k < map.Keys.Length; k++)
        {
            var key = map.Keys[k];
            if (key.IsBlack) { blackKeys[w] = key; continue; }
            whites[w] = key;
            front[w] = key.Polygon[0].x;
            if (matched && MatchKey(detection.Keys[k], key, placement.Lowest))
            {
                // Upstream white outlines begin at the low/high rear shoulders. The
                // high and low front corners follow the optional high-side notch.
                var outline = detection.Keys[k].Outline;
                bool highNotch = k+1 < map.Keys.Length && map.Keys[k+1].IsBlack;
                bool lowNotch = k > 0 && map.Keys[k-1].IsBlack;
                int frontHigh = highNotch ? 4 : 2;
                if (outline != null && outline.Length == 4+(highNotch?2:0)+(lowNotch?2:0))
                {
                    AddSeam(outline[frontHigh], w+1, false);
                    AddSeam(outline[frontHigh+1], w, false);
                    if (!highNotch) AddSeam(outline[1], w+1, true);
                    if (!lowNotch) AddSeam(outline[0], w, true);
                }
            }
            w++;
        }
        front[count] = back[count] = 1;
        int fittedSeams = 0;
        for (int s=1; s<count; s++)
        {
            if (modelFrontN[s] > 0 && cannySeams?[s] != true)
            {
                front[s] = modelFrontSum[s]/modelFrontN[s];
                fittedSeams++;
            }
            back[s] = modelBackN[s] > 0 ? modelBackSum[s]/modelBackN[s] : front[s];
        }

        var gaps = Landmarks(detection.FrontGaps, -.14f, .14f);
        var lows = Landmarks(detection.BlackLow, .10f, .84f);
        var highs = Landmarks(detection.BlackHigh, .10f, .84f);
        for (int s=1; s<count; s++)
        {
            if (cannySeams?[s] != true && Nearby(gaps, new Vector2(front[s],0), .20f/count, .13f, out Vector2 p) &&
                Mathf.Abs(p.x*count - s) <= .36f)
            {
                front[s] = p.x;
                map.MeasuredSeams[s] = true;
            }
        }
        int fittedBlack = 0;
        for (int k=0, seam=0; k<map.Keys.Length; k++)
        {
            var key = map.Keys[k];
            if (!key.IsBlack) { seam++; continue; }
            var shape = new Black(key.Polygon);
            bool measured = key.Observed;
            bool fittedTop = false;
            if (!measured && matched && detection.BlackDepth >= .2f && detection.BlackDepth <= .85f)
                shape.Low.y = shape.High.y = 1f-detection.BlackDepth;
            if (matched && MatchKey(detection.Keys[k], key, placement.Lowest))
            {
                var outline = detection.Keys[k].Outline;
                float lift = detection.HasBlackLift ? PianoOverlay.BlackHeight : 0;
                if (outline != null && outline.Length == 4 &&
                    board.TryPoint(frame,outline[0],lift,out Vector2 bl) && board.TryPoint(frame,outline[1],lift,out Vector2 bh) &&
                    board.TryPoint(frame,outline[2],lift,out Vector2 th) && board.TryPoint(frame,outline[3],lift,out Vector2 tl) &&
                    Mathf.Abs(bl.y-1) < .2f && Mathf.Abs(bh.y-1) < .2f)
                {
                    var modelShape = new Black { Low=tl, High=th, BackLow=bl.x, BackHigh=bh.x };
                    if (modelShape.Fits(front,back,seam))
                    { shape=modelShape; fittedTop=detection.HasBlackLift; fittedBlack++; }
                }
            }
            if (!shape.Fits(front,back,seam))
            {
                // A badly occluded or displaced model edge cannot cross into an adjacent key.
                shape = new Black(ideal.Keys[k].Polygon);
                float shift = front[seam] - (float)seam/count;
                shape.Low.x += shift; shape.High.x += shift;
                float backShift = back[seam] - (float)seam/count;
                shape.BackLow += backShift; shape.BackHigh += backShift;
                measured = false;
                if (!shape.Fits(front,back,seam))
                {
                    float tipY = shape.Low.y;
                    float center = Mathf.Lerp(front[seam],back[seam],tipY);
                    float distanceLow = center-Mathf.Lerp(front[seam-1],back[seam-1],tipY);
                    float distanceHigh = Mathf.Lerp(front[seam+1],back[seam+1],tipY)-center;
                    shape.Low.x = center-.26f*distanceLow;
                    shape.High.x = center+.26f*distanceHigh;
                    shape.BackLow = back[seam]-.26f*(back[seam]-back[seam-1]);
                    shape.BackHigh = back[seam]+.26f*(back[seam+1]-back[seam]);
                }
            }
            // Channels 5/6 predict the front corners at the keybed, the physical
            // x/y directly below the elevated top. Only accept a mutually consistent pair.
            Black footprint = shape;
            if (Nearby(lows,shape.Low,.19f/count,.16f,out Vector2 low) &&
                Nearby(highs,shape.High,.19f/count,.16f,out Vector2 high))
            {
                var observed = shape; observed.Low = low; observed.High = high;
                if (observed.Fits(front,back,seam))
                {
                    footprint=observed; key.FrontBase=new[]{low,high}; measured=true;
                    if(!fittedTop)shape=observed;
                }
            }
            shapes[seam] = footprint;
            key.Polygon = shape.Polygon();
            key.Center = (shape.Low + shape.High + key.Polygon[2] + key.Polygon[3])*.25f;
            key.Observed = measured;
        }

        map.FoundWhiteSeams = map.FoundBlackKeys = 0;
        for (int i = 0; i < count; i++)
        {
            whites[i].Polygon = WhiteOutline(i, front, back,
                blackKeys[i] != null ? shapes[i] : (Black?)null,
                blackKeys[i+1] != null ? shapes[i+1] : (Black?)null);
            if (blackKeys[i] != null && blackKeys[i].Observed) map.FoundBlackKeys++;
            whites[i].Center = new Vector2((front[i]+front[i+1])*.5f,.17f);
            whites[i].Observed = map.MeasuredSeams[i] || map.MeasuredSeams[i+1];
            if (map.MeasuredSeams[i]) map.FoundWhiteSeams++;
        }
        int direct = map.FoundWhiteSeams + map.FoundBlackKeys;
        float fraction = (float)direct / Math.Max(1,map.Keys.Length-1);
        bool hasFit = fittedSeams>0 || fittedBlack>0;
        PianoSegmenter.ClearBlackKeyOpenings(map.Keys);
        map.HasImageEvidence = direct>0 || hasFit;
        map.Confidence = Mathf.Max(fraction,hasFit ? detection.Confidence : 0);
        map.Status = $"Measured {map.FoundWhiteSeams} white seams and {map.FoundBlackKeys} black keys. Fitted {fittedBlack} black outlines.";
        return map;

        void AddSeam(Vector2 pixel, int index, bool rear)
        {
            if (index <= 0 || index >= count || !board.TryPoint(frame,pixel,0,out Vector2 p) ||
                Mathf.Abs(p.x*count-index) > .36f || Mathf.Abs(p.y-(rear?1:0)) > .16f) return;
            if (rear) { modelBackSum[index]+=p.x; modelBackN[index]++; }
            else { modelFrontSum[index]+=p.x; modelFrontN[index]++; }
        }

        List<Vector2> Landmarks(Vector2[] source, float minY, float maxY)
        {
            var list = new List<Vector2>();
            if (hasPeaks && source != null)
                foreach (var pixel in source)
                    if (board.TryPoint(frame,pixel,0,out Vector2 p) && p.y >= minY && p.y <= maxY) list.Add(p);
            return list;
        }
    }

    private static bool MatchKey(KeyNetLayout.Key source, PianoSegmenter.Key key, int lowest)
        => source != null && source.Semitone == key.Midi-lowest && source.Black == key.IsBlack;

    private static bool Nearby(List<Vector2> points, Vector2 target, float maxX, float maxY, out Vector2 hit)
    {
        hit=default;
        float best=float.PositiveInfinity;
        foreach (var p in points)
        {
            float dx=Mathf.Abs(p.x-target.x)/maxX, dy=Mathf.Abs(p.y-target.y)/maxY;
            if (dx>1 || dy>1) continue;
            float score=dx*dx+dy*dy;
            if (score<best) { best=score; hit=p; }
        }
        return !float.IsPositiveInfinity(best);
    }
}
