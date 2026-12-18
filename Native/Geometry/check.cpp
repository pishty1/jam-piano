// Draw an opaque 3-D keyboard independently of the detector and recover a planted pose error.
#include "geometry.h"
#include <opencv2/imgproc.hpp>
#include <opencv2/calib3d.hpp>
#include <array>
#include <algorithm>
#include <cmath>
#include <cstdio>
#include <cstdlib>
#include <vector>
using namespace cv;
using std::vector;
static void require(bool ok,const char* msg){if(!ok){std::fprintf(stderr,"%s\n",msg);std::exit(1);}}
int main(){
    const int w=1280,h=960; float cam[4]={925,920,640,480};
    vector<int> midi;vector<float> xyz;
    const int positions[]={-1,1,-1,2,-1,-1,4,-1,5,-1,6,-1};
    for(int m=37;m<=95;m++){int s=positions[m%12];if(s<0)continue;
        float x=((m/12-3)*7+s)*.0235f; midi.push_back(m);
        for(int j=0;j<4;j++){xyz.push_back(x+(j==0||j==3?-.0067f:.0067f));xyz.push_back(j<2?.052f:.148f);xyz.push_back(.013f);}
    }
    int n=midi.size();float boardWidth=.0235f*35;
    Vec3d center(boardWidth*.50,-.42,.64),f=normalize(Vec3d(boardWidth*.50,.075,0)-center);
    Vec3d right=normalize(f.cross(Vec3d(0,0,1))),down=f.cross(right);
    Matx33d r(right[0],right[1],right[2],down[0],down[1],down[2],f[0],f[1],f[2]);Vec3d tr=-r*center;
    auto uv=[&](Vec3d p){Vec3d q=r*p+tr;return Point(cvRound(cam[0]*q[0]/q[2]+cam[2]),cvRound(cam[1]*q[1]/q[2]+cam[3]));};
    auto render=[&](bool rearHidden){
        Mat img(h,w,CV_8UC4,Scalar(121,111,100,255));
        auto poly=[&](const vector<Vec3d>& verts,uchar shade){
            vector<Point> pts;for(auto v:verts)pts.push_back(uv(v));
            fillConvexPoly(img,pts,Scalar(shade,shade,shade,255),LINE_AA);};
        poly({{0,0,0},{boardWidth,0,0},{boardWidth,.19,0},{0,.19,0}},232);
        if(rearHidden)poly({{0,.147,.013},{boardWidth,.147,.013},{boardWidth,.195,.013},{0,.195,.013}},20);
        for(int i=1;i<35;i++)line(img,uv({i*.0235,0,0}),uv({i*.0235,.148,0}),Scalar(64,64,64,255),1);
        for(int i=0;i<n;i++){
            std::array<Vec3d,4>a,b;
            for(int j=0;j<4;j++){float* p=&xyz[12*i+3*j];a[j]=Vec3d(p[0],p[1],p[2]);b[j]=Vec3d(p[0],p[1]-(j<2?.00234:0),0);}
            for(int j=0;j<4;j++){int q=(j+1)%4;poly({b[j],b[q],a[q],a[j]},25);}
            poly({a[0],a[1],a[2],a[3]},43);
        }
        Mat bottom;flip(img,bottom,0);return bottom;
    };
    float truth[12],seed[12],output[12],stats[12];vector<float> seen(n*12),lines(n*40);
    for(int i=0;i<3;i++)for(int j=0;j<4;j++)truth[4*i+j]=j==3?tr[i]:r(i,j);
    std::copy(truth,truth+12,seed);seed[3]+=.0041f;seed[7]-=.0033f;seed[11]+=.004f;
    int accepted=0;
    for(bool hidden:{false,true}){
        Mat img=render(hidden);
        int result=jam_geometry_fit_lines(img.data,w,h,cam,seed,xyz.data(),midi.data(),n,output,seen.data(),stats,lines.data());
        std::printf("rearHidden=%d result=%d matched=%.0f/%d rawRear=%.0f holdout=%.2f->%.2f px reason=%.0f condition=%.5f\n",
            hidden,result,stats[1],n,stats[9],stats[4],stats[5],stats[11],stats[7]);
        require(stats[1]>=n*.66f,"independent black shafts/noses missing");
        if(hidden)require(stats[9]<n*.20f,"fabricated rear corners on opaque fallboard");
        int usable=0;for(int i=0;i<n;i++)for(int j=0;j<3;j++)if(lines[(i*4+j)*10+9]>0)usable++;
        require(usable>=n*2,"visible line/height constraints missing");
        if(result==1){
            accepted++;require(stats[5]<.75f*stats[4],"held-out keys failed to improve");
            float s2[12];int rc=jam_geometry_compare(img.data,w,h,cam,seed,output,xyz.data(),midi.data(),n,s2);
            require(rc==1&&s2[5]<s2[4]*.8f,"frozen-pose comparison did not improve");
            double before=0,after=0,judgeBefore=0,judgeAfter=0;
            // Judge the physical board in a second oblique camera, never passed to either
            // extractor or solver. Convert each hypothesis out of the exposure's camera frame.
            Vec3d judgeEye(boardWidth*.50+.27,-.31,.54);
            Vec3d jf=normalize(Vec3d(boardWidth*.50,.073,0)-judgeEye),jr=normalize(jf.cross(Vec3d(0,0,1))),jd=jf.cross(jr);
            auto judge=[&](Vec3d world){Vec3d d=world-judgeEye;return Point2d(cam[0]*d.dot(jr)/d.dot(jf),cam[1]*d.dot(jd)/d.dot(jf));};
            for(int j=0;j<n*4;j++){Vec3d p(xyz[j*3],xyz[j*3+1],xyz[j*3+2]);
                auto proj=[&](const float* a){double x=a[0]*p[0]+a[1]*p[1]+a[2]*p[2]+a[3];
                    double y=a[4]*p[0]+a[5]*p[1]+a[6]*p[2]+a[7];double z=a[8]*p[0]+a[9]*p[1]+a[10]*p[2]+a[11];
                    return Point2d(cam[0]*x/z+cam[2],cam[1]*y/z+cam[3]);};
                before+=norm(proj(truth)-proj(seed));after+=norm(proj(truth)-proj(output));
                auto inWorld=[&](const float* a){Vec3d q;for(int i=0;i<3;i++)q[i]=a[4*i]*p[0]+a[4*i+1]*p[1]+a[4*i+2]*p[2]+a[4*i+3];return r.t()*(q-tr);};
                judgeBefore+=norm(judge(p)-judge(inWorld(seed)));judgeAfter+=norm(judge(p)-judge(inWorld(output)));
            }
            std::printf("Known top reprojection mean %.2f -> %.2f px\n",before/(4*n),after/(4*n));
            require(after<before*.65,"solver overfit its image correspondences");
            std::printf("Independent oblique judge %.2f -> %.2f px\n",judgeBefore/(4*n),judgeAfter/(4*n));
            require(judgeAfter<judgeBefore*.7,"fit did not generalize to a separate camera");
        }else require(std::equal(seed,seed+12,output),"rejected pose not restored");
    }
    require(accepted>0,"no actual 6-DOF pose recovered");
    Mat none(h,w,CV_8UC4,Scalar(125,125,125,255));
    require(jam_geometry_fit(none.data,w,h,cam,seed,xyz.data(),midi.data(),n,output,seen.data(),stats)==0&&stats[1]==0,
        "blank scene accepted or created observations");
    Mat sparse=render(false);sparse.colRange(0,570).setTo(Scalar(120,120,120,255));sparse.colRange(695,w).setTo(Scalar(120,120,120,255));
    require(jam_geometry_fit(sparse.data,w,h,cam,seed,xyz.data(),midi.data(),n,output,seen.data(),stats)==0,
        "small unidentifiable crop accepted");
    float wrong[12];std::copy(truth,truth+12,wrong);wrong[3]+=.0235f;
    Mat regular=render(false);
    int alias=jam_geometry_fit(regular.data,w,h,cam,wrong,xyz.data(),midi.data(),n,output,seen.data(),stats);
    std::printf("One-white-key alias result=%d matched=%.0f reason=%.0f\n",alias,stats[1],stats[11]);
    require(alias==0,"one-white-key misassignment gave a plausible pose");
    return 0;
}
