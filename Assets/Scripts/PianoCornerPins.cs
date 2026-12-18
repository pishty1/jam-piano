using UnityEngine;

internal readonly struct PianoKeyboardFormat
{
    internal readonly int Keys, Whites, Lowest;
    private PianoKeyboardFormat(int keys, int whites, int lowest)
    {
        Keys = keys;
        Whites = whites;
        Lowest = lowest;
    }

    internal static readonly PianoKeyboardFormat[] Supported = {
        new(88, 52, 21), new(76, 45, 28), new(61, 36, 36),
        new(49, 29, 36), new(37, 22, 48), new(25, 15, 48)
    };
}

// Pins start at the player's front left, on the tops of the white keys.
public sealed class PianoCornerPins
{
    private readonly Vector3[] pins = new Vector3[4];
    private int format;
    private PianoKeyboardFormat Format => PianoKeyboardFormat.Supported[format];

    public int Count { get; private set; }
    public Vector3[] Rectangle { get; private set; }
    public string Error { get; private set; }
    public int KeyCount => Format.Keys;
    public int WhiteCount => Format.Whites;
    public int LowestMidi => Format.Lowest;
    public float Width => Vector3.Distance(Rectangle[0], Rectangle[1]);
    public float Depth => Vector3.Distance(Rectangle[0], Rectangle[3]);
    internal Vector3 Point(int index) => pins[index];

    public void Reset()
    {
        Count = 0;
        Rectangle = null;
        Error = null;
    }

    public void Undo()
    {
        if (Count > 0) Count--;
        Rectangle = null;
        Error = null;
    }

    public void ChangeFormat(int direction)
    {
        if (Rectangle == null) return;
        int total = PianoKeyboardFormat.Supported.Length;
        format = (format + (direction > 0 ? -1 : 1) + total) % total;
    }

    public bool Pin(Vector3 point)
    {
        if (Rectangle != null) return false;
        Error = null;
        if (!(point.sqrMagnitude < float.PositiveInfinity)) return Reject("Bring the controller back into view.");
        if (Count == 1)
        {
            var front = point - pins[0];
            if (front.magnitude < .15f || front.magnitude > 1.8f || Mathf.Abs(front.normalized.y) > .40f)
                return Reject("Use the far end of the same front edge.");
        }
        if (Count == 2)
        {
            var across = (pins[1] - pins[0]).normalized;
            var side = point - pins[1];
            if (side.magnitude < .045f || side.magnitude > .35f ||
                Mathf.Abs(Vector3.Dot(side.normalized, across)) > .4f ||
                Vector3.Cross(side.normalized, across).y < .65f)
                return Reject("Use the back of the highest white key.");
        }
        if (Count == 3)
        {
            var front = pins[1] - pins[0];
            var rightSide = pins[2] - pins[1];
            var leftSide = point - pins[0];
            if ((leftSide - rightSide).magnitude > Mathf.Min(.05f, .28f * rightSide.magnitude))
                return Reject("Check the back left corner. B undoes a pin.");

            // Average both baselines, preserve tilt, and remove small sideways errors in the depth.
            var width = (front + pins[2] - point) * .5f;
            var depth = Vector3.ProjectOnPlane((leftSide + rightSide) * .5f, width.normalized);
            var centre = (pins[0] + pins[1] + pins[2] + point) * .25f;
            var origin = centre - .5f * (width + depth);
            var rectangle = new[] { origin, origin + width, origin + width + depth, origin + depth };
            for (int i = 0; i < rectangle.Length; i++)
                if (Vector3.Distance(i == 3 ? point : pins[i], rectangle[i]) > .022f)
                    return Reject("Align the pins with the outer white-key corners.");
            Rectangle = rectangle;

            // Full-size white keys are about 23.5 mm wide. Mini keys need the player's selection.
            format = 0;
            for (int i = 1; i < PianoKeyboardFormat.Supported.Length; i++)
                if (Mathf.Abs(Width - PianoKeyboardFormat.Supported[i].Whites * .0235f) <
                    Mathf.Abs(Width - Format.Whites * .0235f)) format = i;
        }
        pins[Count++] = point;
        return true;
    }

    private bool Reject(string cue)
    {
        Error = cue;
        return false;
    }
}

internal sealed class PianoPinMarkers
{
    private readonly GameObject root;
    private readonly LineRenderer outline;
    private readonly LineRenderer[] dots = new LineRenderer[5];

    internal PianoPinMarkers(Transform parent, Material ink)
    {
        root = new GameObject("Keyboard corner pins");
        root.transform.SetParent(parent, false);
        var mint = new Color(.28f, 1f, .78f);
        outline = QuestPianoApp.Line(root.transform, ink, .002f, mint, false);
        for (int i = 0; i < dots.Length; i++)
        {
            var dot = dots[i] = QuestPianoApp.Line(root.transform, ink, .002f, i == 4 ? Color.yellow : mint, true);
            dot.positionCount = 12;
        }
        Hide();
    }

    internal void Hide() => root.SetActive(false);

    internal void Draw(PianoCornerPins pins, Transform head, bool tracked, Vector3 tip)
    {
        root.SetActive(true);
        bool review = pins.Rectangle != null;
        bool cursor = tracked && !review;
        outline.loop = review;
        outline.positionCount = pins.Count + (cursor && pins.Count > 0 ? 1 : 0);
        for (int i = 0; i < dots.Length; i++)
        {
            var dot = dots[i];
            dot.enabled = i < pins.Count || (i == 4 && cursor);
            if (!dot.enabled) continue;
            var point = i == 4 ? tip : review ? pins.Rectangle[i] : pins.Point(i);
            if (i < pins.Count) outline.SetPosition(i, point);
            for (int j = 0; j < dot.positionCount; j++)
            {
                float angle = 2f * Mathf.PI * j / dot.positionCount;
                dot.SetPosition(j, point + .005f * (Mathf.Cos(angle) * head.right + Mathf.Sin(angle) * head.up));
            }
        }
        if (cursor && pins.Count > 0) outline.SetPosition(pins.Count, tip);
    }
}
