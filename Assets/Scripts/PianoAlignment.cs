using UnityEngine;

public sealed class PianoAlignment
{
    public enum Tool { None, Slide, Height, Turn, Tilt }
    public Tool Selected { get; private set; }
    public bool Demonstrating { get; private set; }
    private bool stickReady;
    private float started;
    private const float Duration = 1.6f;

    public void Select(Tool tool, float now)
    {
        Selected = tool;
        Demonstrating = tool != Tool.None;
        stickReady = false;
        started = now;
    }

    // The working fit is read-only here. Only intentional stick movement returns true.
    public bool Sample(Vector3[] fit, Vector2 stick, float now, float delta, Vector3[] display)
    {
        float magnitude = stick.magnitude;
        if (magnitude < .18f) stickReady = true;
        bool edit = Selected != Tool.None && stickReady && magnitude > .22f;
        if (edit) Demonstrating = false;
        float phase = Mathf.Clamp01((now - started) / Duration);
        if (phase >= 1f) Demonstrating = false;
        Vector2 amount = Vector2.zero;
        if (edit)
        {
            amount = stick.normalized * Mathf.InverseLerp(.22f, 1f, magnitude) * Mathf.Min(delta, .05f);
        }
        else if (Demonstrating)
        {
            // Show each supported stick axis in turn, coming to rest between examples.
            bool twoAxes = Selected == Tool.Slide || Selected == Tool.Tilt;
            bool horizontal = twoAxes ? phase < .5f : Selected == Tool.Turn;
            float segment = twoAxes ? Mathf.Repeat(phase * 2f, 1f) : phase;
            float pulse = Mathf.Sin(Mathf.PI * segment);
            amount = (horizontal ? Vector2.right : Vector2.up) * (.55f * pulse * pulse);
        }

        var right = (fit[1] - fit[0]).normalized;
        var up = Vector3.Cross(fit[3] - fit[0], right).normalized;
        var back = Vector3.Cross(right, up);
        var shift = Vector3.zero;
        var rotation = Quaternion.identity;
        switch (Selected)
        {
            case Tool.Slide: shift = (right * amount.x + back * amount.y) * .07f; break;
            case Tool.Height: shift = up * amount.y * .07f; break;
            case Tool.Turn: rotation = Quaternion.AngleAxis(amount.x * 12f, up); break;
            case Tool.Tilt:
                rotation = Quaternion.AngleAxis(-amount.y * 12f, right) * Quaternion.AngleAxis(-amount.x * 12f, back);
                break;
        }
        var centre = (fit[0] + fit[2]) * .5f;
        for (int i = 0; i < 4; i++) display[i] = fit[i] + shift + (rotation * (fit[i] - centre) - (fit[i] - centre));
        return edit;
    }
}
