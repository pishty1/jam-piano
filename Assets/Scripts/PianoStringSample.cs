using System;

internal static class PianoStringSample
{
    internal const int Rate = 24000;

    internal static float[] Create(int root)
    {
        const int rate=Rate;
        double hz=440*Math.Pow(2,(root-69)/12.0);
        var data=new float[rate*5];
        double[] amplitudes={.53,.23,.13,.07,.035};
        for (int h=1;h<=amplitudes.Length;h++)
        {
            // Leave headroom below Nyquist for upward transposition.
            double omega=2*Math.PI*hz*h*Math.Sqrt(1+.00006*h*h)/rate;
            if (omega>Math.PI*.68) break;
            double a=0,b=Math.Sin(omega),coef=2*Math.Cos(omega);
            double gain=amplitudes[h-1],decay=Math.Exp(-(1+.48*h+hz/2100)/rate);
            for (int i=0;i<data.Length;i++)
            {
                data[i]+=(float)(gain*a);
                double next=coef*b-a;
                a=b;b=next;gain*=decay;
            }
        }
        for(int i=0;i<120;i++) data[i]*=i/120f;
        for(int i=1;i<=240;i++) data[data.Length-i]*=i/240f;
        return data;
    }
}
