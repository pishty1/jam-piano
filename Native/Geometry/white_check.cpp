// Independent subpixel renderer. The stronger second horizontal rail in front of the
// playing surface is intentionally placed close to the seed of each white-key lip.
#include "geometry.h"
#include <algorithm>
#include <cmath>
#include <cstdio>
#include <cstdlib>
#include <vector>

namespace {
struct P {float x,y;};
constexpr int W=540,H=240,keys=9;
constexpr float pitch=46,slope=.12f,lipSlope=.047f;
float front(float x){return 122+lipSlope*x;}
float seam(int s,float y){return 53+s*pitch+slope*(y-132);}
P corner(int s){float x=(53+s*pitch+slope*(122-132))/(1-slope*lipSlope);return {x,front(x)};}
struct Scene {bool noTopBoundary=false,doubleSeams=false,occluded=false,wideDark=false,straightFace=false;};
std::vector<unsigned char> render(Scene scene){
    std::vector<unsigned char> pixels(W*H*4);
    for(int y=0;y<H;y++)for(int x=0;x<W;x++){
        float ly=y-front(x);bool top=ly<=0,face=!top&&ly<16;
        float tone=top||face?(top||scene.noTopBoundary?151:57):(scene.straightFace?60:9);
        float closest=1000;
        for(int s=0;s<=keys;s++){
            float dx=x-seam(s,y)-(!top&&!scene.straightFace?.43f*std::max(0.f,ly):0.f);
            closest=std::min(closest,std::abs(dx));
            if(scene.doubleSeams)closest=std::min(closest,std::abs(dx-8.f));
        }
        if(top||face)tone-= (top?83:29)*std::exp(-.5f*closest*closest/(scene.wideDark?65.f:.83f));
        if(!top&&!face&&ly<18)tone=48; // narrow bright trim below the dark fascia.
        float noise=1.4f*std::sin(x*2.7f+y*.83f);float r=tone*1.1f+noise,g=tone*.95f+noise,b=tone*.80f+noise;
        if(scene.occluded&&x>140&&x<250&&y>55&&y<155){r=154;g=83;b=62;}
        auto i=4*((H-1-y)*W+x);
        pixels[i]=(unsigned char)std::max(0.f,r);pixels[i+1]=(unsigned char)std::max(0.f,g);
        pixels[i+2]=(unsigned char)std::max(0.f,b);pixels[i+3]=255;
    }
    return pixels;
}
std::vector<float> seeds(float dx,float dy) {
    std::vector<float> f;
    auto add=[&](P a,P b,int kind,int slot){
        float v[]={a.x+dx,a.y+dy,b.x+dx,b.y+dy,pitch,pitch*lipSlope,kind?-slope:1.f,kind?-1.f:0.f,(float)kind,(float)slot};
        f.insert(f.end(),v,v+10);
    };
    for(int i=0;i<=keys;i++){
        P a=corner(i),rear={a.x-63*slope,a.y-63};
        add(a,rear,0,i);if(i<keys)add(a,corner(i+1),1,i);
    }
    return f;
}
void check(bool ok,const char* m){if(!ok){std::fprintf(stderr,"%s\n",m);std::exit(1);}}

void checkCannySeam() {
    constexpr int width=160, height=96;
    std::vector<uint8_t> image(width*height*4);
    for(int y=0;y<height;y++) for(int x=0;x<width;x++) {
        uint8_t* pixel=&image[4*(y*width+x)];
        pixel[0]=pixel[1]=pixel[2]=((x>=59 && x<=61) || x>=110) ? 80 : 170;
        pixel[3]=(x==58 || x==62 || x==110) ? 255 : 0;
    }
    const float features[][10]={
        {64,10,64,85,24,0,24,0,0,1},
        {110,10,110,85,24,0,24,0,0,2},
        {64,10,64,85,24,0,24,0,1,1}
    };
    float lines[3][8]{};
    auto original=image;
    int hits=jam_canny_seams(image.data(),width,height,features[0],3,lines[0],image.data());
    check(hits==1 && lines[0][7]>0 && !lines[1][7] && !lines[2][7],
          "Canny must require opposing seam flanks and ignore front-lip rows");
    check(std::abs(lines[0][3]-60)<=1 && std::abs(lines[0][5]-60)<=1,
          "Canny seam must move from the prediction to the middle of the physical gap");
    auto alpha=[&](int x){ return image[4*(50*width+x)+3]; };
    check(alpha(60)>alpha(58) && alpha(60)>alpha(62) && alpha(110)==255,
          "Surface preview must collapse the two flanks without erasing unrelated edges");
    for(size_t i=0;i<image.size();i++) if(i%4!=3)
        check(image[i]==original[i],"Canny ink changed the underlying camera color");
    float disagreement[]={1,0,67,67,20,67,75,.8f};
    hits=jam_canny_seams(original.data(),width,height,features[0],1,disagreement,nullptr);
    check(hits==0 && disagreement[2]==67 && disagreement[7]==.8f,
          "Disagreeing seam must preserve the existing line");
    std::puts("Canny paired flanks, one-sided edge rejection and surface ink checks passed.");
}
}
int main(){
    checkCannySeam();
    auto raw=render({});auto f=seeds(7.2f,10.4f);int n=(int)f.size()/10;
    std::vector<float> out(n*8);auto run=[&](const auto& pixels,const auto& input){return jam_geometry_white(pixels.data(),W,H,input.data(),(int)input.size()/10,out.data());};
    int total=run(raw,f);double sum0=0,sum1=0;int ng=0,nl=0;
    for(int i=0;i<n;i++)if(out[8*i+7]>0){
        int k=(int)f[10*i+8],s=(int)f[10*i+9];P c=corner(s);
        if(k){c.x+=pitch*.5f;c.y=front(c.x);nl++;}else{c.y-=31;c.x=seam(s,c.y);ng++;}
        sum0+=std::abs(out[8*i]*7.2+out[8*i+1]*10.4);sum1+=std::abs(out[8*i]*c.x+out[8*i+1]*c.y-out[8*i+2]);
    }
    std::printf("Upper key surface: %d seams, %d lips, mean normal error %.2f -> %.2f px\n",ng,nl,sum0/total,sum1/total);
    check(ng>=8&&nl>=7&&sum1/total<1.0,"surface lines did not recover independent truth");
    // An artificial case transition on its own would be stronger than many real lips.
    auto casing=render({true,false,false,false});run(casing,f);
    for(int i=0;i<n;i++)if((int)f[10*i+8]==1)check(out[8*i+7]==0,"case border became a white top lip");
    casing=render({true,false,false,false,true});run(casing,f);
    for(int i=0;i<n;i++)if((int)f[10*i+8]==1)check(out[8*i+7]==0,"straight pale fascia groove validated the medium-grey cabinet rail");
    auto dup=render({false,true,false,false});run(dup,f);
    for(int i=0;i<n;i++)if(!f[10*i+8])check(out[8*i+7]==0,"two plausible dark seams produced an identity");
    auto broad=render({false,false,false,true});run(broad,f);
    for(int i=0;i<n;i++)if(!f[10*i+8])check(out[8*i+7]==0,"wide dark stripe became a narrow white seam");
    auto hand=render({false,false,true,false});run(hand,f);
    check(out[8*(2*3)+7]==0 && out[8*(2*3+1)+7]==0,"obscured key contour accepted");
    auto reversed=f;for(int i=0;i<n;i++)if(f[10*i+8]){reversed[10*i+6]*=-1;reversed[10*i+7]*=-1;}
    run(raw,reversed);for(int i=0;i<n;i++)if(f[10*i+8])check(!out[8*i+7],"wrong-facing top lip accepted");
    auto invalid=f;invalid[10*6+9]=invalid[10*4+9];run(raw,invalid);
    check(!out[8*6+7]&&!out[8*4+7],"duplicate slot silently reused");
    auto off=f;for(int i=0;i<n;i++){off[10*i]-=3*W;off[10*i+2]-=3*W;}
    check(run(raw,off)==0,"clipped ROI produced evidence");
    std::vector<unsigned char> flat(W*H*4,150);check(run(flat,f)==0,"uniform room produced keyboard metrics");
    std::puts("Casing-only, ambiguous repeated line, occlusion, wrong-facing model, duplicate slots and clipping checks passed.");
}
