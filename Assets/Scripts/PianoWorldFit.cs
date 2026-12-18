using System;
using UnityEngine;

// A snapshot of the calibrated optical projection. No Unity scene or camera handles are retained.
public readonly struct PianoCameraView
{
    public readonly int Width, Height;
    public readonly DateTime Timestamp;
    public readonly Vector3 Origin, Forward;
    private readonly Vector3 right, up;
    private readonly Vector2 lowerSlope, slopeExtent;

    public PianoCameraView(int width, int height, DateTime timestamp, Vector3 origin,
        Vector3 right, Vector3 up, Vector3 forward, Vector2 bottomLeftSlope, Vector2 topRightSlope)
    {
        Width = width;
        Height = height;
        Timestamp = timestamp;
        Origin = origin;
        this.right = right;
        this.up = up;
        Forward = forward;
        lowerSlope = bottomLeftSlope;
        slopeExtent = topRightSlope - bottomLeftSlope;
    }

    // Homogeneous camera UVs map pixel centres to the bottom-up exposure texture.
    internal Matrix4x4 TextureProjection()
    {
        Vector3 x = (right - Forward * lowerSlope.x) * ((Width-1f)/(Width*slopeExtent.x)) + Forward * (.5f/Width);
        Vector3 y = (up - Forward * lowerSlope.y) * ((Height-1f)/(Height*slopeExtent.y)) + Forward * (.5f/Height);
        Vector3 origin = Origin;
        Vector4 Row(Vector3 v) => new Vector4(v.x,v.y,v.z,-Vector3.Dot(v,origin));
        var m = new Matrix4x4();
        m.SetRow(0,Row(x)); m.SetRow(1,Row(y)); m.SetRow(2,Row(Forward));
        return m;
    }

    internal PianoCameraView RelativeTo(Pose anchor)
    {
        Quaternion inv = Quaternion.Inverse(anchor.rotation);
        return new PianoCameraView(Width, Height, Timestamp, inv * (Origin - anchor.position),
            inv * right, inv * up, inv * Forward, lowerSlope, lowerSlope + slopeExtent);
    }

    internal PianoCameraView Cropped(RectInt crop)
    {
        Vector2 slopeStep = new Vector2(slopeExtent.x / (Width - 1), slopeExtent.y / (Height - 1));
        Vector2 low = lowerSlope + Vector2.Scale(slopeStep, new Vector2(crop.x, crop.y));
        Vector2 high = low + Vector2.Scale(slopeStep, new Vector2(crop.width - 1, crop.height - 1));
        return new PianoCameraView(crop.width, crop.height, Timestamp, Origin, right, up, Forward, low, high);
    }

    // Native seam fits use top-down pixel centres, including when the exposure is resized.
    internal void WriteFeature(float[] rows, int offset, Vector3 a, Vector3 b, Vector3 across,
        Vector3 inward, int kind, int slot, int width, int height)
    {
        var mid=(a+b)*.5f;
        var pa=Project(a); var pb=Project(b); var pm=Project(mid);
        var step=Project(mid+across)-pm;
        var positive=kind==0 ? step : Project(mid+inward)-pm;
        float sx=(float)width/Width, sy=(float)height/Height;
        rows[offset]=(pa.x+.5f)*sx-.5f; rows[offset+1]=(Height-.5f-pa.y)*sy-.5f;
        rows[offset+2]=(pb.x+.5f)*sx-.5f; rows[offset+3]=(Height-.5f-pb.y)*sy-.5f;
        rows[offset+4]=step.x*sx; rows[offset+5]=-step.y*sy;
        rows[offset+6]=positive.x*sx; rows[offset+7]=-positive.y*sy;
        rows[offset+8]=kind; rows[offset+9]=slot;
    }

    public bool Contains(Vector2 p) => Width > 1 && Height > 1 &&
        p.x >= 0 && p.y >= 0 && p.x <= Width - 1 && p.y <= Height - 1;

    public Ray RayAt(Vector2 pixel)
    {
        float x = lowerSlope.x + pixel.x * slopeExtent.x / (Width - 1);
        float y = lowerSlope.y + pixel.y * slopeExtent.y / (Height - 1);
        return new Ray(Origin, Forward + right * x + up * y);
    }

    internal Vector3 HomogeneousPixel(Vector3 point)
    {
        Vector3 delta = point-Origin;
        float depth = Vector3.Dot(Forward,delta);
        return new Vector3((Vector3.Dot(right,delta)-depth*lowerSlope.x)*(Width-1)/slopeExtent.x,
            (Vector3.Dot(up,delta)-depth*lowerSlope.y)*(Height-1)/slopeExtent.y, depth);
    }

    public Vector2 Project(Vector3 point)
    {
        Vector3 delta = point - Origin;
        float depth = Vector3.Dot(Forward, delta);
        if (depth <= 0) return new Vector2(float.NaN, float.NaN);
        return new Vector2(
            (Vector3.Dot(right, delta) / depth - lowerSlope.x) * (Width - 1) / slopeExtent.x,
            (Vector3.Dot(up, delta) / depth - lowerSlope.y) * (Height - 1) / slopeExtent.y);
    }
}

public sealed class PianoCameraFrame
{
    public readonly Color32[] Pixels;
    public readonly PianoCameraView View;
    public int Width => View.Width;
    public int Height => View.Height;
    public DateTime Timestamp => View.Timestamp;
    public Vector3 Origin => View.Origin;
    public Ray RayAt(Vector2 pixel) => View.RayAt(pixel);
    public Vector2 Project(Vector3 world) => View.Project(world);

    public PianoCameraFrame(Color32[] pixels, PianoCameraView view)
    {
        Pixels = pixels;
        View = view;
    }
}

public static class PianoWorldFit
{
    // A nominal 6 cm stereo baseline gives about 4.3 degrees of parallax at 80 cm.
    private const float MinimumBaseline = .025f;
    private const float MinimumAngleSine = .023f;

    public static bool TryPoint(PianoCameraView a, Vector2 pointA, PianoCameraView b, Vector2 pointB,
        out Vector3 world)
    {
        world = default;
        if (!a.Contains(pointA) || !b.Contains(pointB)) return false;
        Vector3 baseline = b.Origin - a.Origin;
        if (baseline.sqrMagnitude < MinimumBaseline * MinimumBaseline) return false;

        var d1 = a.RayAt(pointA).direction;
        var d2 = b.RayAt(pointB).direction;
        float cosine = Vector3.Dot(d1, d2);
        float sineSquared = Vector3.Cross(d1, d2).sqrMagnitude;
        if (!(sineSquared > MinimumAngleSine * MinimumAngleSine) || cosine <= 0) return false;

        // Closest points on the two optical rays, constrained to be in front of both cameras.
        float alongA = Vector3.Dot(d1, baseline);
        float alongB = Vector3.Dot(d2, baseline);
        float distanceA = (alongA - cosine * alongB) / sineSquared;
        float distanceB = (cosine * alongA - alongB) / sineSquared;
        if (!(distanceA > .10f && distanceA < 3f && distanceB > .10f && distanceB < 3f)) return false;
        Vector3 hitA = a.Origin + d1 * distanceA;
        Vector3 hitB = b.Origin + d2 * distanceB;
        Vector3 midpoint = (hitA + hitB) * .5f;
        // Reject points off the same epipolar line (e.g. a finger masquerading as a corner).
        float maxMiss = Mathf.Clamp(.011f * Mathf.Min(distanceA, distanceB), .004f, .014f);
        if ((hitA - hitB).sqrMagnitude > maxMiss * maxMiss) return false;
        if (!Reprojects(a, midpoint, pointA, 4.5f) || !Reprojects(b, midpoint, pointB, 4.5f)) return false;
        world = midpoint;
        return true;
    }

    // Independently detected end peaks catch a whole-key offset that can still produce a
    // mathematically valid stereo rectangle when a tracked fit lags a moving head.
    public static bool CorroboratesCorners(Vector2[] corners, Vector3[] peaks, int whites)
    {
        if (corners == null || corners.Length != 4 || peaks == null || peaks.Length != 4 || whites < 1)
            return false;
        float sum = 0, weight = 0;
        bool left = false, right = false;
        for (int i = 0; i < 4; i++)
        {
            Vector3 peak = peaks[i];
            if (peak.z < .30f) continue;
            Vector2 row = i < 2 ? corners[1] - corners[0] : corners[2] - corners[3];
            float pitch = row.magnitude / whites;
            if (pitch < 2) return false;
            Vector2 delta = (Vector2)peak - corners[i];
            float along = Vector2.Dot(delta, row.normalized) / pitch;
            if (delta.magnitude > Mathf.Max(10f, pitch * 1.12f)) return false;
            sum += peak.z * along;
            weight += peak.z;
            if (i == 0 || i == 3) left = true; else right = true;
        }
        return left && right && weight > 0 && Mathf.Abs(sum / weight) < .42f;
    }

    // FL, FR, BR, BL. An upright player's right and the direction away from them define the top face.
    public static bool TryRectangle(Vector3[] measured, int whiteCount, out Vector3[] worldCorners)
    {
        worldCorners = null;
        if (measured == null || measured.Length != 4 || whiteCount < 1 || whiteCount > 75) return false;
        var across = ((measured[1] - measured[0]) + (measured[2] - measured[3])) * .5f;
        var away = ((measured[3] - measured[0]) + (measured[2] - measured[1])) * .5f;
        float pitch = across.magnitude / whiteCount;
        if (!(pitch >= .012f && pitch <= .032f)) return false;
        var axis = across.normalized;
        away -= axis * Vector3.Dot(away, axis);
        float depth = away.magnitude;
        if (!(depth >= .068f && depth <= .235f)) return false;
        if (Vector3.Dot(Vector3.Cross(away / depth, axis), Vector3.up) < .76f) return false;
        var center = (measured[0] + measured[1] + measured[2] + measured[3]) * .25f;
        across *= .5f;
        away *= .5f;
        var rect = new[] { center - across - away, center + across - away,
            center + across + away, center - across + away };
        float tolerance = Mathf.Max(.008f, pitch * .86f);
        for (int i = 0; i < 4; i++)
        {
            if (!((rect[i] - measured[i]).sqrMagnitude <= tolerance * tolerance)) return false;
        }
        worldCorners = rect;
        return true;
    }

    public static bool TryFit(PianoCameraView a, Vector2[] cornersA, PianoCameraView b, Vector2[] cornersB,
        int whiteCount, out Vector3[] worldCorners, out string reason)
    {
        worldCorners = null;
        reason = "Keep the same keyboard edges in view.";
        if (cornersA == null || cornersB == null || cornersA.Length != 4 || cornersB.Length != 4)
            return false;
        if ((a.Origin - b.Origin).sqrMagnitude < MinimumBaseline * MinimumBaseline)
        {
            reason = "Move your head a little left or right.";
            return false;
        }

        for (int i = 0; i < 4; i++)
            if (!TryPoint(a, cornersA[i], b, cornersB[i], out _))
                return false;
        // The diagonals of a physical rectangle bisect one another. In a perspective image
        // the screen fractions at the crossing give the relative optical depths of all
        // four corners. Fit a single depth to all four opposite-camera rays to suppress
        // the large depth jitter of separately triangulated pixels.
        if (!TryPlanarCorners(a, cornersA, b, cornersB, out var fromA) ||
            !TryPlanarCorners(b, cornersB, a, cornersA, out var fromB)) return false;
        var measured = new Vector3[4];
        for (int i = 0; i < 4; i++)
            measured[i] = (fromA[i] + fromB[i]) * .5f;
        if (!TryRectangle(measured, whiteCount, out var fitted)) return false;
        if (!FitsImage(a, cornersA, fitted, whiteCount) || !FitsImage(b, cornersB, fitted, whiteCount))
            return false;
        worldCorners = fitted;
        reason = null;
        return true;
    }

    private static bool TryPlanarCorners(PianoCameraView view, Vector2[] image, PianoCameraView other,
        Vector2[] otherImage, out Vector3[] corners)
    {
        corners = null;
        Vector2 d02 = image[2] - image[0], d13 = image[3] - image[1];
        float determinant = d02.x * d13.y - d02.y * d13.x;
        if (Mathf.Abs(determinant) < 20f) return false;
        Vector2 offset = image[1] - image[0];
        float t = (offset.x * d13.y - offset.y * d13.x) / determinant;
        float u = (offset.x * d02.y - offset.y * d02.x) / determinant;
        if (!(t > .08f && t < .92f && u > .08f && u < .92f)) return false;
        var depthRatios = new[] { 2 * (1 - t), 2 * (1 - u), 2 * t, 2 * u };
        var basis = new Vector3[4];
        Vector3 baseline = other.Origin - view.Origin;
        float numerator = 0, denominator = 0;
        for (int i = 0; i < 4; i++)
        {
            Vector3 ray = view.RayAt(image[i]).direction;
            basis[i] = ray * (depthRatios[i] / Vector3.Dot(ray, view.Forward));
            Vector3 constraint = other.RayAt(otherImage[i]).direction;
            Vector3 projected = basis[i] - constraint * Vector3.Dot(constraint, basis[i]);
            numerator += Vector3.Dot(projected, baseline - constraint * Vector3.Dot(constraint, baseline));
            denominator += projected.sqrMagnitude;
        }
        if (denominator < 1e-5f) return false;
        float centerDepth = numerator / denominator;
        if (!(centerDepth > .10f && centerDepth < 3f)) return false;
        for (int i = 0; i < 4; i++)
            basis[i] = view.Origin + basis[i] * centerDepth;
        corners = basis;
        return true;
    }

    private static bool FitsImage(PianoCameraView view, Vector2[] detected, Vector3[] fitted, int whites)
    {
        float frontPitch = Vector2.Distance(detected[0], detected[1]) / whites;
        float rearPitch = Vector2.Distance(detected[3], detected[2]) / whites;
        for (int i = 0; i < 4; i++)
        {
            float tolerance = Mathf.Clamp((i < 2 ? frontPitch : rearPitch) * .38f, 2f, 10f);
            if (!Reprojects(view, fitted[i], detected[i], tolerance)) return false;
        }
        return true;
    }

    private static bool Reprojects(PianoCameraView view, Vector3 point, Vector2 pixel, float tolerance)
    {
        return (view.Project(point) - pixel).sqrMagnitude <= tolerance * tolerance;
    }
}
