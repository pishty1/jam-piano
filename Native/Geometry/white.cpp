#include "geometry.h"
#include <opencv2/core.hpp>
#include <algorithm>
#include <array>
#include <cmath>
#include <vector>

namespace {
using cv::Point2f;
float length(Point2f p) { return std::sqrt(p.dot(p)); }
float cross(Point2f a,Point2f b){return a.x*b.y-a.y*b.x;}
float clamp(float x,float lo,float hi){return std::min(hi,std::max(lo,x));}
struct Color { float y, red, blue; };
struct Image {
    const uint8_t* rgba; int width,height;
    bool inside(Point2f p) const { return p.x>=1 && p.y>=1 && p.x<width-2 && p.y<height-2; }
    Color sample(Point2f p) const {
        int x=(int)p.x,y=(int)p.y;
        auto row=[&](int j){return rgba+4*((height-1-j)*width+x);};
        const auto* a=row(y);const auto* b=row(y+1);
        float dx=p.x-x,dy=p.y-y;
        auto channel=[&](int k){return (a[k]+dx*(a[k+4]-a[k]))*(1-dy)+(b[k]+dx*(b[k+4]-b[k]))*dy;};
        float r=channel(0),g=channel(1),blue=channel(2),sum=std::max(25.f,r+g+blue);
        return {.25f*r+.625f*g+.125f*blue,r/sum,blue/sum};
    }
};
struct Seed {
    Point2f a,b,pitch,positive,n,along;
    float scale,len;
    int kind,slot;
    bool valid;
};
struct Line {Point2f n,a,b;float c=0,quality=0;};
struct Hit {float t,shift,strength;};
float median(std::vector<float> x){auto m=x.begin()+x.size()/2;std::nth_element(x.begin(),m,x.end());return *m;}
float chroma(Color a,Color b){return std::abs(a.red-b.red)+std::abs(a.blue-b.blue);}

// A dark, narrow valley with two white shoulders. A one-sided step or the
// margin of a dark key cannot identify an internal white seam.
float seamResponse(const Image& im,Point2f p,Point2f n,float scale){
    float flank=clamp(.083f*scale,2,4.4f);
    auto a=im.sample(p-n*flank),b=im.sample(p+n*flank),mid=im.sample(p);
    if(std::min(a.y,b.y)<29 || chroma(a,b)>.16f ||
       std::abs(a.y-b.y)>std::max(25.f,.26f*std::max(a.y,b.y)))return 0;
    float valley=std::min(a.y,b.y)-mid.y;
    if(valley<std::max(5.5f,.055f*std::min(a.y,b.y)))return 0;
    float far=std::min(im.sample(p-n*(2*flank)).y,im.sample(p+n*(2*flank)).y);
    if(valley<.52f*std::max(0.f,far-mid.y))return 0;
    return valley;
}

// A white top has the same bright surface immediately behind the edge and farther
// into the key. A jump from the case to the dim front face fails this test.
// Use the known inward direction so the opposite sign cannot match.
float lipResponse(const Image& im,Point2f p,Point2f n,float scale){
    float step=clamp(scale*.060f,1.5f,3.4f);
    auto top=im.sample(p+n*step), face=im.sample(p-n*step);
    auto deeper=im.sample(p+n*clamp(.40f*scale,6,23));
    auto beyond=im.sample(p-n*clamp(.11f*scale,2.5f,6.5f));
    if(top.y<36 || top.y<.76f*deeper.y || top.y>1.36f*deeper.y+9 ||
       face.y<std::max(10.f,.17f*top.y) || beyond.y<.13f*top.y ||
       chroma(top,deeper)>.13f || (face.y>35 && chroma(top,face)>.19f))return 0;
    float jump=top.y-face.y, fast=im.sample(p+n*.8f).y-im.sample(p-n*.8f).y;
    if(jump<std::max(10.f,.095f*top.y) || fast<.24f*jump || deeper.y-beyond.y<.55f*jump)return 0;
    return .48f*jump+.52f*fast;
}

bool scan(const Image& im,const Seed& f,float t,Hit& hit){
    Point2f p=f.a+(f.b-f.a)*t;
    float radius=std::min(f.kind?28.f:23.f,(f.kind?.42f:.35f)*f.scale);
    float extra=f.kind?clamp(.4f*f.scale,6,23):2*clamp(.084f*f.scale,2,4.5f);
    if(!im.inside(p-f.n*(radius+extra)) || !im.inside(p+f.n*(radius+extra)))return false;
    int steps=(int)std::floor(2*radius);
    std::array<float,115> response{};
    int best=0;
    for(int j=0;j<=2*steps;j++){
        Point2f at=p+f.n*((j-steps)*.5f);
        response[j]=f.kind?lipResponse(im,at,f.n,f.scale):seamResponse(im,at,f.n,f.scale);
        if(response[j]>response[best])best=j;
    }
    if(best<1||best>=2*steps || response[best]<(f.kind?9.f:6.f))return false;
    float exclusion=clamp(.12f*f.scale,2.8f,7.f),alternate=0;
    for(int i=0;i<=2*steps;i++)if(std::abs(i-best)*.5f>exclusion)alternate=std::max(alternate,response[i]);
    if(alternate>.76f*response[best])return false;
    float cur=response[best],lo=response[best-1],hi=response[best+1];
    float sub=clamp(.25f*(hi-lo)/std::max(.01f,2*cur-lo-hi),-.45f,.45f);
    hit={t,(best-steps)*.5f+sub,cur};return true;
}

Line measure(const Image& im,const Seed& f){
    std::vector<Hit> hits;for(int k=0;k<9;k++){
        Hit h{};if(scan(im,f,.10f+.10f*k,h))hits.push_back(h);
    }
    if(hits.size()<6)return {};
    std::vector<float> slopes;
    for(auto a:hits)for(auto b:hits)if(b.t-a.t>.28f)slopes.push_back((b.shift-a.shift)/(b.t-a.t));
    if(slopes.empty())return {};
    float slope=median(slopes);std::vector<float> offsets;
    for(auto h:hits)offsets.push_back(h.shift-slope*(h.t-.5f));
    float intercept=median(offsets),limit=clamp(.030f*f.scale,.85f,1.75f);
    std::vector<float> strengths;float t0=1,t1=0;
    double sw=0,st=0,ss=0,stt=0,sts=0;
    for(auto h:hits){
        if(std::abs(h.shift-(intercept+slope*(h.t-.5f)))>limit)continue;
        sw++;st+=h.t;ss+=h.shift;stt+=h.t*h.t;sts+=h.t*h.shift;
        t0=std::min(t0,h.t);t1=std::max(t1,h.t);strengths.push_back(h.strength);
    }
    if(sw<6 || sw<hits.size()*.74 || t1-t0<.57f || t0>.32f || t1<.68f)return {};
    slope=(sw*sts-st*ss)/(sw*stt-st*st);float start=(ss-slope*st)/sw;
    if(std::abs(slope)>.23f*f.len || std::max(std::abs(start),std::abs(start+slope))>.44f*f.scale)return {};
    auto at=[&](float t){return f.a+(f.b-f.a)*t+f.n*(start+t*slope);};
    Line l{};l.a=at(t0);l.b=at(t1);
    auto chord=l.b-l.a;l.n=Point2f(chord.y,-chord.x)*(1.f/length(chord));
    if(l.n.dot(f.n)<0)l.n=-l.n;
    l.c=l.n.dot((l.a+l.b)*.5f);
    l.quality=std::min(.99f,.30f+.042f*(float)sw+.20f*std::min(1.f,median(strengths)/40));
    return l;
}

// At a top-front corner the measured seam must reach the bright surface immediately
// behind the candidate lip. Extrapolating a seam across a featureless dark fascia
// down to the case is not evidence of a top-front corner.
bool reachesLip(const Image& im,const Seed& gap,const Line& seam,const Line& lip,Point2f end){
    Point2f dir=seam.b-seam.a;dir*=1.f/length(dir);
    if(dir.dot(gap.along)<0)dir=-dir;
    float dot=lip.n.dot(dir);
    if(dot<.22f)return false;
    Point2f anchor=seam.a+dir*((lip.c-lip.n.dot(seam.a))/dot);
    if(length(anchor-end)>std::max(4.f,.46f*gap.scale))return false;
    float flank=clamp(.083f*gap.scale,2,4.4f);
    auto valleyAt=[&](float distance){
        Point2f p=anchor+dir*distance;
        if(!im.inside(p-seam.n*(2*flank+2))||!im.inside(p+seam.n*(2*flank+2)))return 0.f;
        return std::max(seamResponse(im,p,seam.n,gap.scale),
            std::max(seamResponse(im,p-seam.n*.7f,seam.n,gap.scale),seamResponse(im,p+seam.n*.7f,seam.n,gap.scale)));
    };
    std::vector<float> interior;
    for(float t:{.41f,.53f,.67f}){
        float strength=valleyAt(std::min(t*gap.scale,.82f*gap.len));
        if(strength>0)interior.push_back(strength);
    }
    if(interior.size()<2)return false;
    // When the direction of a dark groove on the fascia happens to coincide with
    // its direction on the key top, its weakened contrast still exposes the false
    // termination at the case rail. Compare with this very seam, in this exposure.
    int supported=0;float threshold=std::max(6.f,.50f*median(interior));
    for(float t:{.07f,.12f,.19f,.27f}){
        if(valleyAt(clamp(t*gap.scale,1.6f,13))>=threshold)supported++;
    }
    return supported>=3;
}
}

// One region of interest per white feature. A supplied slot is a seed identity;
// image lines alone cannot distinguish a register shifted by an octave.
extern "C" int jam_geometry_white(const uint8_t* rgba,int width,int height,const float* features,int count,float* lines){
    if(!rgba||!features||!lines||count<1||count>256||width<40||height<32||width>4096||height>4096)return -1;
    std::fill(lines,lines+count*8,0);
    try{
        Image im{rgba,width,height};std::vector<Seed> seeds(count);std::vector<Line> found(count);
        int slots[2][76];for(auto& row:slots)std::fill(row,row+76,-1);
        for(int i=0;i<count;i++){
            auto f=features+10*i;bool finite=true;
            for(int k=0;k<10;k++)finite&=std::isfinite(f[k]);if(!finite)continue;
            if(f[8]!=0 && f[8]!=1)continue;
            if(f[9]<0 || f[9]>75 || f[9]!=std::floor(f[9]))continue;
            auto& s=seeds[i];s.a={f[0],f[1]};s.b={f[2],f[3]};s.pitch={f[4],f[5]};s.positive={f[6],f[7]};
            s.kind=(int)f[8];s.slot=(int)f[9];s.len=length(s.b-s.a);
            if(s.len<11 || s.len>3.f*std::max(width,height) || length(s.positive)<.0001f)continue;
            s.along=(s.b-s.a)*(1.f/s.len);s.n={s.along.y,-s.along.x};
            if(s.n.dot(s.positive)<0)s.n=-s.n;
            s.scale=s.kind?length(s.pitch):s.n.dot(s.pitch);
            if(s.scale<10 || s.scale>235 || s.n.dot(s.positive)<.16f*length(s.positive))continue;
            if(s.kind && (s.along.dot(s.pitch)<.70f*s.scale || s.len<.49f*s.scale || s.len>1.63f*s.scale))continue;
            auto& prior=slots[s.kind][s.slot];
            if(prior!=-1){if(prior>=0)seeds[prior].valid=false;prior=-2;continue;}
            prior=i;s.valid=true;
        }
        // Adjacent identities must actually advance by roughly one local projected pitch.
        for(int kind=0;kind<=1;kind++)for(int slot=1;slot<76;slot++){
            int l=slots[kind][slot-1],r=slots[kind][slot];if(l<0||r<0)continue;
            auto& a=seeds[l];auto& b=seeds[r];Point2f v=(a.pitch+b.pitch)*.5f;
            float advance=(b.a-a.a).dot(v)/std::max(1.f,v.dot(v));
            if(advance<.48f||advance>1.60f){a.valid=false;b.valid=false;}
        }
        for(int i=0;i<count;i++)if(seeds[i].valid)found[i]=measure(im,seeds[i]);
        int accepted=0;
        for(int i=0;i<count;i++){
            auto& l=found[i];auto& s=seeds[i];if(!(l.quality>0))continue;
            if(s.kind){
                int supporters=0,available=0;
                for(int k=0;k<2;k++){
                    int at=s.slot+k;if(at>75)continue;int j=slots[0][at];
                    if(j<0 || !seeds[j].valid || !found[j].quality)continue;
                    available++;
                    if(reachesLip(im,seeds[j],found[j],l,k?s.b:s.a))supporters++;
                }
                if(!supporters || (available==2&&supporters<2))continue;
            }
            float* out=lines+i*8;out[0]=l.n.x;out[1]=l.n.y;out[2]=l.c;out[3]=l.a.x;out[4]=l.a.y;
            out[5]=l.b.x;out[6]=l.b.y;out[7]=l.quality;accepted++;
        }
        return accepted;
    }catch(...){std::fill(lines,lines+count*8,0);return -1;}
}
