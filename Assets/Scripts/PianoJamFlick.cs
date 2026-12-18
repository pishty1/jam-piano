using System;

// Measure lateral travel along the piano. Returning through the center rearms either direction.
internal sealed class PianoJamFlick
{
    private bool tracking, waitingForCenter;
    private float center, started;

    internal int Sample(bool raised,float position,float now)
    {
        if(!raised) { tracking=false; return 0; }
        if(!tracking)
        {
            tracking=true;
            waitingForCenter=false;
            center=position;
            started=now;
            return 0;
        }
        float travel=position-center;
        if(waitingForCenter)
        {
            if(Math.Abs(travel)<.035f)waitingForCenter=false;
            return 0;
        }
        if(now-started<.15f || Math.Abs(travel)<.09f)return 0;
        waitingForCenter=true;
        return Math.Sign(travel);
    }
}

// Only a tracked, lowered hand rearms the picker after a deliberate raise.
internal sealed class PianoJamRaise
{
    private bool latched;
    private float held;

    internal bool Sample(bool tracked,bool raised,bool canOpen,float elapsed)
    {
        if(tracked && !raised) latched=false;
        if(!tracked || !raised || !canOpen || latched) { held=0; return false; }
        held+=Math.Min(.1f,elapsed);
        if(held<.25f)return false;
        latched=true;
        return true;
    }
}
