#include "geometry.h"
#include <opencv2/calib3d.hpp>
#include <opencv2/imgproc.hpp>
#include <algorithm>
#include <array>
#include <cmath>
#include <limits>
#include <vector>

namespace {
using namespace cv;
using std::array;
using std::vector;
using Quad = array<Point2f,4>;
using Solid = array<Point3d,4>;
constexpr int pitch = 32, back = 34, nose = 149, height = 189;

float median(vector<float> a) {
    if (a.empty()) return 0;
    auto m=a.begin()+a.size()/2; std::nth_element(a.begin(),m,a.end()); return *m;
}
bool inside(Point2f p, int w, int h, float margin=1) {
    return p.x>=margin && p.y>=margin && p.x<w-margin && p.y<h-margin;
}
Point2f project(const Matx33d& h, Point2f p) {
    Vec3d v=h*Vec3d(p.x,p.y,1);
    return Point2f((float)(v[0]/v[2]),(float)(v[1]/v[2]));
}
int slot(int note) {
    static const int slots[]={-1,1,-1,2,-1,-1,4,-1,5,-1,6,-1};
    return note<0 || note>127 || slots[note%12]<0 ? -1 : note/12*7+slots[note%12];
}
struct Side { float a,b; float x(float y) const {return a+b*y;} };
struct Candidate { Side lo,hi; float front, rear, quality; bool hasRear, toeVisible[2]; Point2f toe[2]; float toeSlope; float center; };
struct Match { int key; Candidate raw; Quad points; };
struct Detection { Matx33d rectify, inverse; vector<Match> matches; int candidates=0; };

bool regression(vector<Point2f> points, Side& side) {
    if(points.size()<12)return false;
    Vec4f line;
    fitLine(points,line,DIST_HUBER,0,.01,.01);
    if(std::abs(line[1])<.8)return false;
    side.b=line[0]/line[1];side.a=line[2]-side.b*line[3];
    vector<float> residual;for(auto p:points)residual.push_back(std::abs(side.x(p.y)-p.x));
    return median(residual)<1.55 && points.back().y-points.front().y>=43;
}
int gray(const Mat& m,int x,int y){return m.ptr<unsigned char>(y)[x];}

// Follow measured horizontal runs. Rectification defines a search window and scale,
// while run boundaries, side-line slopes and end transitions come solely from RGB.
bool candidate(const Mat& g,const Mat& mask,const Mat& valid,float hint,Candidate& c) {
    vector<Point2f> left,right;
    for(int y=back+15;y<=nose-19;y+=4) {
        int x=cvRound(hint); if(x<20||x>=g.cols-20 || !gray(valid,x,y))continue;
        int pick=-1;
        for(int d=0;d<=8 && pick<0;d++)
            for(int z:{x-d,x+d}) if(gray(mask,z,y)){pick=z;break;}
        if(pick<0)continue;
        int l=pick,r=pick;
        while(l>3 && gray(mask,l-1,y))l--;while(r<g.cols-4 && gray(mask,r+1,y))r++;
        if(r-l<7 || r-l>31 || !gray(valid,l-3,y) || !gray(valid,r+3,y))continue;
        auto sharpen=[&](int edge,bool low) {
            float weight=0,total=0;
            for(int j=edge-2;j<=edge+2;j++) {
                float delta=std::max(0,(gray(g,j-1,y)-gray(g,j+1,y))*(low?1:-1));
                weight+=delta;total+=j*delta;
            }
            return weight>16?total/weight:(float)edge;
        };
        float lo=sharpen(l,true),hi=sharpen(r,false);
        if(gray(g,l-3,y)-gray(g,l+3,y)<9 || gray(g,r+3,y)-gray(g,r-3,y)<9)continue;
        left.emplace_back(lo,y);right.emplace_back(hi,y);
    }
    if(!regression(left,c.lo)||!regression(right,c.hi))return false;
    c.center=(c.lo.x(90)+c.hi.x(90))*.5f;
    if(c.hi.x(90)-c.lo.x(90)<8 || c.hi.x(90)-c.lo.x(90)>29 || std::abs(c.lo.b-c.hi.b)>.18f)return false;
    auto intensity=[&](int y)->float {
        float sum=0;
        for(float t:{.2f,.35f,.5f,.65f,.8f}) {
            int x=cvRound(c.lo.x(y)*(1-t)+c.hi.x(y)*t);
            if(x<1||x>=g.cols-1||!gray(valid,x,y))return -1000;
            sum+=gray(g,x,y);
        }
        return sum/5;
    };
    auto transition=[&](int begin,int end,int direction,float& position)->float {
        float best=0,second=0; int bestY=0;
        vector<float> responses(end-begin+1);
        for(int y=begin;y<=end;y++) {
            float a=intensity(y+direction*3),b=intensity(y-direction*3),aa=intensity(y+direction*6),bb=intensity(y-direction*6);
            if(std::min(std::min(a,b),std::min(aa,bb))<0)continue;
            float contrast=std::min(a-b,aa-bb);
            responses[y-begin]=contrast;
            if(contrast>best){best=contrast;bestY=y;}
        }
        if(!bestY)return 0;
        float total=0,weight=0;
        for(int y=begin;y<=end;y++) {
            float v=responses[y-begin];
            if(std::abs(y-bestY)>7)second=std::max(second,v);
            else if(v>.75f*best){ total+=y*v;weight+=v;}
        }
        position=weight>0?total/weight:bestY;
        return second>.90f*best ? 0 : best;
    };
    float f=transition(nose-22,nose+29,1,c.front);
    if(f<18)return false;
    // The raised shaft can bend into a wider, narrower or slanted visible sidewall at
    // the toe. Its line intersection with the nose is not an observed physical corner.
    // Fit the bright/dark toe edge itself, then find where its contrast actually stops.
    float leftX=c.lo.x(c.front),rightX=c.hi.x(c.front),span=rightX-leftX;
    int xmin=std::max(6,(int)std::floor(leftX-.48f*span)),xmax=std::min(g.cols-7,(int)std::ceil(rightX+.48f*span));
    vector<Point2f> toeRow;
    for(int x=xmin;x<=xmax;x++){
        if(x<leftX+.25f*span || x>rightX-.25f*span)continue;
        int mid=cvRound(c.front),at=mid;float best=0;
        for(int y=mid-7;y<=mid+7;y++){
            float diff=gray(g,x,y+2)-gray(g,x,y-2);
            if(diff>best){best=diff;at=y;}
        }
        if(best>=15)toeRow.emplace_back(x,at);
    }
    float toeY=c.front;c.toeSlope=0;
    if(toeRow.size()>=4){
        Vec4f line;fitLine(toeRow,line,DIST_HUBER,0,.01,.01);
        if(std::abs(line[0])>.82f){
            c.toeSlope=line[1]/line[0];
            toeY=line[3]+c.toeSlope*(c.center-line[2]);
        }
    }
    auto edgeY=[&](float x){return toeY+c.toeSlope*(x-c.center);};
    vector<float> strengths(xmax-xmin+1),core;
    for(int x=xmin;x<=xmax;x++){
        int y=cvRound(edgeY(x));
        if(y<8 || y>=g.rows-8 || !gray(valid,x,y-6) || !gray(valid,x,y+6))continue;
        // Separate true vertical-toe transitions from thin white seams and shadow gradients.
        float v=(gray(g,x,y+2)+gray(g,x,y+3)-gray(g,x,y-2)-gray(g,x,y-3))*.5f;
        strengths[x-xmin]=std::max(0.f,v);
        if(x>=leftX+.27f*span && x<=rightX-.27f*span)core.push_back(v);
    }
    float threshold=std::max(12.f,.48f*median(core));
    for(int side=0;side<2;side++){
        int dir=side?1:-1,centerX=cvRound(.5f*(leftX+rightX));
        for(int x=centerX;x+dir>=xmin && x+dir<=xmax;x+=dir){
            float a=strengths[x-xmin],b=strengths[x+dir-xmin];
            if(a<threshold || b>=threshold)continue;
            if(x+2*dir<xmin || x+2*dir>xmax || strengths[x+2*dir-xmin]>=threshold)continue;
            float u=x+dir*(a-threshold)/std::max(.001f,a-b);
            if(std::abs(u-centerX)>.12f*span && std::abs(u-centerX)<.94f*span){
                c.toeVisible[side]=true;c.toe[side]={u,edgeY(u)};
            }
            break;
        }
    }
    c.front=toeY;
    c.hasRear=transition(back-22,back+23,-1,c.rear)>=24;
    c.quality=std::min(.98f,.48f+.012f*left.size()+.0025f*f);
    return true;
}

bool detect(const uint8_t* rgba,int w,int h,const vector<Quad>& predicted,const int* midi,Detection& out,float* observed) {
    int n=(int)predicted.size(),first=slot(midi[0]);
    vector<Point2f> from,to;
    for(int j=0;j<n;j++) {
        float x=(2+slot(midi[j])-first)*pitch;
        for(int k=0;k<4;k++){
            auto p=predicted[j][k];
            if(!std::isfinite(p.x)||!std::isfinite(p.y)||std::abs(p.x)>8*w||std::abs(p.y)>8*h)continue;
            from.push_back(p);to.emplace_back(x+(k==0||k==3?-.29f:.29f)*pitch,k<2?nose:back);
        }
    }
    if(from.size()<8)return false;
    Mat hh=findHomography(from,to,0); if(hh.empty())return false;
    out.rectify=Matx33d(hh);out.inverse=out.rectify.inv();
    int rw=(4+slot(midi[n-1])-first)*pitch;
    if(rw<=0||rw>3100)return false;
    Mat bottom(h,w,CV_8UC4,const_cast<uint8_t*>(rgba)),g,bright,mask,valid;
    // One warp reads the bottom-up native snapshot. No orientation convention is leaked to callers.
    Matx33d flip(1,0,0,0,-1,h-1,0,0,1);
    Mat rect;
    warpPerspective(bottom,rect,out.rectify*flip,Size(rw,height),INTER_LINEAR,BORDER_CONSTANT,Scalar(128,128,128,0));
    cvtColor(rect,g,COLOR_RGBA2GRAY);
    // The fourth channel of an image is not a sensor-validity flag. Actual raw camera
    // producers may set it to zero. Warp a binary source mask instead.
    Mat sensor(h,w,CV_8U,Scalar(255));
    warpPerspective(sensor,valid,out.rectify,Size(rw,height),INTER_NEAREST,BORDER_CONSTANT);
    erode(valid,valid,getStructuringElement(MORPH_RECT,Size(7,7)));
    GaussianBlur(g,g,Size(3,3),.65);
    morphologyEx(g,bright,MORPH_CLOSE,getStructuringElement(MORPH_RECT,Size(49,3)));
    mask=Mat::zeros(g.size(),CV_8U);
    for(int y=0;y<height;y++)for(int x=0;x<rw;x++)
        if(gray(valid,x,y) && gray(bright,x,y)-gray(g,x,y)>std::max(14,gray(bright,x,y)*14/100)) mask.ptr<uchar>(y)[x]=255;
    Mat mid=mask(Rect(0,back+33,rw,43)).clone();
    morphologyEx(mid,mid,MORPH_OPEN,getStructuringElement(MORPH_RECT,Size(5,5)));
    vector<vector<Point>> contours;findContours(mid,contours,RETR_EXTERNAL,CHAIN_APPROX_SIMPLE);
    vector<Candidate> candidates;
    for(auto& contour:contours) {
        Rect b=boundingRect(contour);
        if(b.height<29||b.width<8||b.width>39||contourArea(contour)<160)continue;
        Candidate c{};
        if(candidate(g,mask,valid,b.x+b.width*.5f,c)) candidates.push_back(c);
    }
    std::sort(candidates.begin(),candidates.end(),[](auto& a,auto& b){return a.center<b.center;});
    out.candidates=(int)candidates.size();
    int m=out.candidates;
    vector<float> values((n+1)*(m+1));vector<unsigned char> trace(values.size());
    auto idx=[&](int i,int j){return i*(m+1)+j;};
    for(int i=1;i<=n;i++)for(int j=1;j<=m;j++){
        int k=idx(i,j);values[k]=values[idx(i-1,j)];trace[k]=1;
        if(values[idx(i,j-1)]>values[k]){values[k]=values[idx(i,j-1)];trace[k]=2;}
        auto& c=candidates[j-1];auto& q=predicted[i-1];
        Vec2f mid{};
        for(auto p:q){auto v=project(out.rectify,p);mid+=Vec2f(v.x,v.y)*.25f;}
        float dx=std::abs(mid[0]-c.center)/pitch;
        if(!std::isfinite(dx)||dx>.51f)continue;
        float cost=values[idx(i-1,j-1)]+c.quality+.20f-1.4f*dx*dx;
        if(cost>values[k]){values[k]=cost;trace[k]=3;}
    }
    for(int i=n,j=m;i>0&&j>0;){
        int action=trace[idx(i,j)];if(action==1){i--;continue;}if(action==2){j--;continue;}if(action!=3)break;
        i--;j--;auto c=candidates[j];Match match{i,c,{}};
        for(int k=0;k<4;k++){
            if(k>=2&&!c.hasRear)continue;
            float y=k<2?c.front:c.rear,x=(k==0||k==3?c.lo:c.hi).x(y);
            auto p=project(out.inverse,{x,y});if(!inside(p,w,h,3))continue;
            if(k<2) {
                float fy=c.front+c.toeSlope*(x-c.center);
                match.points[k]=project(out.inverse,{x,fy});
                if(!c.toeVisible[k])continue;
                p=project(out.inverse,c.toe[k]);
            }else match.points[k]=p;
            int at=(i*4+k)*3;
            observed[at]=p.x;observed[at+1]=p.y;observed[at+2]=c.quality;
        }
        if(inside(match.points[0],w,h,3)&&inside(match.points[1],w,h,3))out.matches.push_back(match);
    }
    std::reverse(out.matches.begin(),out.matches.end());return true;
}

struct Pose { Matx33d r;Vec3d t; };
Vec3d vec(Point3d p){return Vec3d(p.x,p.y,p.z);}
Point2f image(const Pose& pose, const Vec4d& k,Point3d p){
    Vec3d q=pose.r*vec(p)+pose.t;
    if(q[2]<.04)return {NAN,NAN};
    return {(float)(q[0]/q[2]*k[0]+k[2]),(float)(q[1]/q[2]*k[1]+k[3])};
}
struct Line { Point3d world; Point2f n; float c; int role; };
struct KeyObs { int index;vector<Line> lines; vector<Point3d> object;vector<Point2f> pixels; };
void addLine(KeyObs& data,Point2f a,Point2f b,Point3d world,int role){
    Point2f d=b-a;float len=norm(d);if(len<4)return;
    Point2f n(-d.y/len,d.x/len);data.lines.push_back({world,n,n.dot(a),role});
}
Solid bottom(const Solid& top) {
    Solid b=top;
    for(int i=0;i<4;i++){b[i].z=0; if(i<2)b[i].y-=std::min(.0024,.18*top[i].z);}
    return b;
}
// Each visible external line selects its exposed foot or raised-cap model independently.
// Their 2-D intersection can lie on neither surface; only true same-height intersections feed PnP.
KeyObs geometry(const Detection& d,const Match& m,const Solid& top,const Pose& seed,const Vec4d& k){
    KeyObs result{};result.index=m.key;Solid foot=bottom(top);
    auto canonical=[&](Point3d pt){return project(d.rectify,image(seed,k,pt));};
    auto model=[&](int a,int b,int axis,int sign){
        auto h=canonical((top[a]+top[b])*.5),f=canonical((foot[a]+foot[b])*.5);
        return ((axis==0?f.x-h.x:f.y-h.y)*sign>.3f);
    };
    int footSide[2]={(int)model(0,3,0,-1),(int)model(1,2,0,1)};
    bool noseFoot=model(0,1,1,1);
    for(int side=0;side<2;side++){
        auto line=side==0?m.raw.lo:m.raw.hi;int far=3-side;
        auto& edge=footSide[side]?foot:top;
        Point2f a=project(d.inverse,{line.x(63),63}),b=project(d.inverse,{line.x(117),117});
        for(double t:{.27,.72})addLine(result,a,b,edge[side]*(1-t)+edge[far]*t,1+side);
        auto& front=noseFoot?foot:top;
        addLine(result,m.points[0],m.points[1],front[side],0);
        if(m.raw.toeVisible[side]){result.object.push_back(front[side]);result.pixels.push_back(project(d.inverse,m.raw.toe[side]));}
        if(m.raw.hasRear && m.points[2]!=Point2f() && m.points[3]!=Point2f()){
            bool rearFoot=model(3,2,1,-1);auto& rear=rearFoot?foot:top;
            addLine(result,m.points[3],m.points[2],rear[far],3);
            if(footSide[side]==rearFoot){result.object.push_back(rear[far]);result.pixels.push_back(m.points[far]);}
        }
    }
    return result;
}
double residual(const Pose& p,const Vec4d& k,const Line& l) {
    auto q=image(p,k,l.world);if(!std::isfinite(q.x))return 1000;
    return q.dot(l.n)-l.c;
}
double loss(const Pose& p,const Vec4d& k,const vector<Line>& lines,bool robust=false){
    double sum=0;for(auto& l:lines){double r=std::abs(residual(p,k,l));sum+=robust&&r>2?4*r-4:r*r;}
    return std::sqrt(sum/std::max<size_t>(1,lines.size()));
}
Pose step(const Pose& p,Point3d pivot,const Vec<double,6>& dx) {
    Matx33d dr;Rodrigues(Vec3d(dx[0],dx[1],dx[2])*.12,dr);
    Pose next{dr*p.r,p.t};next.t+=p.r*vec(pivot)-next.r*vec(pivot)+Vec3d(dx[3],dx[4],dx[5])*.04;
    return next;
}
// Damped robust point-to-line LM. A shaft's tangential coordinate is deliberately unconstrained.
bool refine(Pose& p,const Vec4d& k,const vector<Line>& lines,Point3d pivot,float& condition){
    double lambda=.001;
    for(int it=0;it<25;it++){
        Mat j((int)lines.size(),6,CV_64F),err((int)lines.size(),1,CV_64F);
        for(int a=0;a<6;a++){Vec<double,6> delta=Vec<double,6>::all(0);delta[a]=.003;
            Pose plus=step(p,pivot,delta),minus=step(p,pivot,-delta);
            for(int i=0;i<j.rows;i++)j.at<double>(i,a)=(residual(plus,k,lines[i])-residual(minus,k,lines[i]))/.006;}
        for(int i=0;i<j.rows;i++){double r=residual(p,k,lines[i]),w=std::sqrt(std::min(1.,2./std::max(.0001,std::abs(r))));
            err.at<double>(i)=r*w;for(int a=0;a<6;a++)j.at<double>(i,a)*=w;}
        Mat singular;SVD::compute(j,singular);condition=(float)(singular.at<double>(5)/std::max(.001,singular.at<double>(0)));
        if(condition<.0025f)return false;
        Mat h=j.t()*j;for(int a=0;a<6;a++)h.at<double>(a,a)+=lambda*std::max(1.,h.at<double>(a,a));
        Mat solution; if(!solve(h,-j.t()*err,solution,DECOMP_CHOLESKY))return false;
        Vec<double,6> delta; for(int a=0;a<6;a++)delta[a]=solution.at<double>(a);
        Pose trial=step(p,pivot,delta);
        if(loss(trial,k,lines,true)<loss(p,k,lines,true)){
            p=trial;lambda=std::max(.00001,lambda*.4);if(norm(delta)<.0008)break;
        }else{lambda*=6;if(lambda>1000)break;}
    }
    return true;
}
bool baseValid(const uint8_t* data,int w,int h,const int* midi,int n,float* observed,float* stats){
    if(!data||!midi||!observed||!stats||n<2||n>55||w<64||h<48||w>4096||h>4096)return false;
    std::fill(observed,observed+n*12,0);std::fill(stats,stats+12,0);
    for(int i=0;i<n;i++)if(slot(midi[i])<0||(i>0&&midi[i]<=midi[i-1]))return false;
    return true;
}
}  // namespace

extern "C" int jam_geometry_detect(const uint8_t* rgba,int w,int h,const float* predicted,const int* midi,int n,float* observed,float* stats){
    if(!predicted||!baseValid(rgba,w,h,midi,n,observed,stats))return -1;
    try{
        vector<Quad> q(n);for(int i=0;i<n*4;i++)q[i/4][i%4]={predicted[i*2],predicted[i*2+1]};
        Detection d;if(!detect(rgba,w,h,q,midi,d,observed))return 0;
        stats[0]=d.candidates;stats[1]=(float)d.matches.size();for(auto& m:d.matches)if(m.raw.hasRear)stats[9]++;
        return (int)d.matches.size();
    }catch(...){return -1;}
}

namespace {
bool unpack(const float* a,Pose& p){
    for(int i=0;i<3;i++){for(int j=0;j<3;j++)p.r(i,j)=a[i*4+j];p.t[i]=a[i*4+3];}
    return checkRange(Mat(p.r)) && checkRange(Mat(p.t)) && std::abs(determinant(p.r)-1)<.015 && norm(p.r.t()*p.r-Matx33d::eye())<.035;
}
int analyze(const uint8_t* rgba,int w,int h,const float* intr,const float* seed12,const float* xyz,const int* midi,int n,
            float* output,float* observed,float* stats,float* linesOut,const float* compare){
    if(!intr||!seed12||!xyz||!output||!baseValid(rgba,w,h,midi,n,observed,stats))return -1;
    std::copy(seed12,seed12+12,output);
    if(linesOut)std::fill(linesOut,linesOut+n*40,0);
    Pose seed;if(!unpack(seed12,seed))return -1;
    Vec4d k(intr[0],intr[1],intr[2],intr[3]);if(!(k[0]>35 && k[1]>35 && k[0]<w*8 && k[1]<h*8 && k[2]>=0 && k[2]<w && k[3]>=0 && k[3]<h))return -1;
    vector<Quad> predicted(n);vector<Solid> objects(n);
    for(int i=0;i<n*4;i++){
        Point3d p(xyz[i*3],xyz[i*3+1],xyz[i*3+2]);
        if(!std::isfinite(p.x)||!std::isfinite(p.y)||!std::isfinite(p.z)||std::abs(p.x)>3||std::abs(p.y)>.5||p.z<0||p.z>.06)return -1;
        objects[i/4][i%4]=p;predicted[i/4][i%4]=image(seed,k,p);
    }
    Detection d;if(!detect(rgba,w,h,predicted,midi,d,observed)){stats[11]=1;return 0;}
    stats[0]=d.candidates;stats[1]=(float)d.matches.size();
    vector<KeyObs> obs;int shorts=0,longs=0;
    for(auto& m:d.matches){
        if(m.raw.hasRear)stats[9]++;
        auto o=geometry(d,m,objects[m.key],seed,k);
        if(linesOut){
            int counts[4]{};
            for(auto& l:o.lines){int r=l.role,at=(m.key*4+r)*10;
                if(counts[r]>=2)continue;
                linesOut[at]=l.n.x;linesOut[at+1]=l.n.y;linesOut[at+2]=l.c;
                int p=at+3+3*counts[r]++;
                linesOut[p]=(float)l.world.x;linesOut[p+1]=(float)l.world.y;linesOut[p+2]=(float)l.world.z;
                if(counts[r]==2)linesOut[at+9]=m.raw.quality;
            }
        }
        if(!obs.empty() && o.index==obs.back().index+1){
            int gap=slot(midi[o.index])-slot(midi[obs.back().index]);
            float spacing=(m.raw.center-d.matches[obs.size()-1].raw.center)/pitch;
            if(gap==1 && spacing>.60f && spacing<1.42f)shorts++;
            if(gap==2 && spacing>1.50f && spacing<2.45f)longs++;
        }
        obs.push_back(std::move(o));
    }
    if(obs.size()<5 || shorts<2 || longs<1){stats[11]=2;return 0;}
    int expected=0;
    for(auto& q:predicted){auto p=(q[0]+q[1])*.5f; if(inside(p,w,h,10))expected++;}
    if(obs.size()<.46f*expected){stats[11]=3;return 0;}
    double span=objects[obs.back().index][1].x-objects[obs.front().index][0].x;
    stats[8]=(float)span;if(span<.125){stats[11]=4;return 0;}
    vector<Line> train,held,all;vector<Point3d> pts;vector<Point2f> pix;
    for(size_t i=0;i<obs.size();i++){
        // Entire keys are reserved for testing. A different edge on the same key is not a holdout.
        bool hold=(i%3==1)||(obs.size()==5&&i==4);auto& subset=hold?held:train;
        stats[hold?3:2]++;subset.insert(subset.end(),obs[i].lines.begin(),obs[i].lines.end());
        all.insert(all.end(),obs[i].lines.begin(),obs[i].lines.end());
        if(!hold){pts.insert(pts.end(),obs[i].object.begin(),obs[i].object.end());pix.insert(pix.end(),obs[i].pixels.begin(),obs[i].pixels.end());}
    }
    Pose fit=seed;
    if(compare){
        if(!unpack(compare,fit))return -1;
        stats[4]=(float)loss(seed,k,all);stats[5]=(float)loss(fit,k,all);
        return 1;
    }
    if(train.size()<18||held.size()<9){stats[11]=5;return 0;}
    Point3d pivot=(objects[obs.front().index][0]+objects[obs.back().index][2])*.5;
    // Use PnP only for actual visible 3D corners on at least two physical depth rows.
    // With an obscured rear rail the supplied pose initializes the constrained contour LM.
    double lo=1e6,hi=-1e6;for(auto p:pts){lo=std::min(lo,p.y);hi=std::max(hi,p.y);}
    if(pts.size()>=8 && hi-lo>.035){
        Matx33d K(k[0],0,k[2],0,k[1],k[3],0,0,1);Vec3d rv,tv=seed.t;Rodrigues(seed.r,rv);Mat inliers;
        if(solvePnPRansac(pts,pix,K,noArray(),rv,tv,true,80,3.,.995,inliers,SOLVEPNP_ITERATIVE) && inliers.total()>=6){
            vector<Point3d>a;vector<Point2f>b;for(int j=0;j<inliers.rows;j++){int t=inliers.at<int>(j);a.push_back(pts[t]);b.push_back(pix[t]);}
            solvePnPRefineLM(a,b,K,noArray(),rv,tv);
            Pose proposed;Rodrigues(rv,proposed.r);proposed.t=tv;
            if(norm(proposed.r*vec(pivot)+tv-seed.r*vec(pivot)-seed.t)<.040 && loss(proposed,k,train,true)<loss(seed,k,train,true))fit=proposed;
        }
    }
    if(!refine(fit,k,train,pivot,stats[7])){stats[11]=6;return 0;}
    stats[4]=(float)loss(seed,k,held);stats[5]=(float)loss(fit,k,held);stats[6]=(float)loss(fit,k,train,true);
    Vec3d diff;Rodrigues(fit.r*seed.r.t(),diff);stats[10]=(float)(180/CV_PI*norm(diff));
    double maxChange=0;for(auto& solid:objects)for(auto p:solid)
        maxChange=std::max(maxChange,norm(fit.r*vec(p)+fit.t-seed.r*vec(p)-seed.t));
    vector<float> pitchPixels;for(auto& m:d.matches)
        pitchPixels.push_back((float)norm(predicted[m.key][0]-predicted[m.key][1])/.58f);
    float scale=median(pitchPixels);
    if(stats[10]>6.5f || maxChange>.037 || (span<(objects.back()[1].x-objects.front()[0].x)*.30 && maxChange>.013)){
        stats[11]=7;return 0;
    }
    if(stats[5]>std::min(4.2f,.17f*scale) || stats[6]>std::min(4.f,.16f*scale) ||
       stats[5]>stats[4]+.13f || (maxChange>.003 && (stats[5]>stats[4]-.18f || stats[5]>.94f*stats[4]))){
        stats[11]=8;return 0;
    }
    for(int i=0;i<3;i++){for(int j=0;j<3;j++)output[4*i+j]=(float)fit.r(i,j);output[4*i+3]=(float)fit.t[i];}
    return 1;
}
}

extern "C" int jam_geometry_fit_lines(const uint8_t* rgba,int w,int h,const float* k,const float* seed,const float* xyz,
        const int* midi,int n,float* pose,float* observed,float* stats,float* lines){
    try{return analyze(rgba,w,h,k,seed,xyz,midi,n,pose,observed,stats,lines,nullptr);}catch(...){if(stats)stats[11]=9;return -1;}
}
extern "C" int jam_geometry_fit(const uint8_t* rgba,int w,int h,const float* k,const float* seed,const float* xyz,
        const int* midi,int n,float* pose,float* observed,float* stats){
    return jam_geometry_fit_lines(rgba,w,h,k,seed,xyz,midi,n,pose,observed,stats,nullptr);
}
extern "C" int jam_geometry_compare(const uint8_t* rgba,int w,int h,const float* k,const float* seed,const float* candidate,
        const float* xyz,const int* midi,int n,float* stats){
    if(!candidate||n<2||n>55)return -1;
    try{
        float pose[12];vector<float> observed(n*12);
        return analyze(rgba,w,h,k,seed,xyz,midi,n,pose,observed.data(),stats,nullptr,candidate);
    }catch(...){if(stats)stats[11]=9;return -1;}
}

// The preview texture retains the camera's bottom-up row order for direct Unity upload.
// Both detectors receive the identical downsampled image.
extern "C" JAM_EXPORT int jam_edge_preview_rgba(const uint8_t* source, int width, int height,
    uint8_t* rgba, int outWidth, int outHeight, int canny) {
    if (!source || !rgba || width <= 0 || height <= 0 || outWidth <= 0 || outHeight <= 0) return 0;
    try {
        cv::Mat input(height, width, CV_8UC4, const_cast<uint8_t*>(source));
        cv::Mat reduced(outHeight, outWidth, CV_8UC4, rgba);
        cv::resize(input, reduced, reduced.size(), 0, 0, cv::INTER_AREA);
        if (canny) {
            cv::Mat gray, edges;
            cv::cvtColor(reduced, gray, cv::COLOR_RGBA2GRAY);
            cv::GaussianBlur(gray, gray, cv::Size(3,3), .8);
            cv::Canny(gray, edges, 20, 60, 3, true);
            cv::insertChannel(edges, reduced, 3);
        }
        return 1;
    } catch (const cv::Exception&) { return 0; }
}
