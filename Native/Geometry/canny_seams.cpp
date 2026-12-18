// Paired Canny flanks on the exposed part of each predicted white-to-white boundary.
// Model rows and output lines use the same top-down camera convention as jam_geometry_white.
#include "geometry.h"
#include <opencv2/imgproc.hpp>
#include <algorithm>
#include <cmath>
#include <vector>

namespace {
using cv::Point2f;
struct Hit { float t, shift, width; };
struct Field { cv::Mat gray, edge, gx, gy; };

float median(std::vector<float> values) {
    auto mid=values.begin()+values.size()/2;
    std::nth_element(values.begin(),mid,values.end());
    return *mid;
}
float brightness(const cv::Mat& img, Point2f p) {
    return img.at<uint8_t>(cvRound(p.y),cvRound(p.x));
}

// Localize inside the two detected flanks using the original exposure. A pixel in
// the reduced Canny mask can cover several camera pixels on an oblique keyboard.
float fullResolutionOffset(const cv::Mat& rgba, Point2f a, Point2f b, Point2f normal, float gap) {
    const float radius=std::clamp(.75f*gap+1.f,3.f,7.f);
    auto intensity=[&](Point2f p) {
        auto at=[&](int x,int y) {
            const auto pixel=rgba.at<cv::Vec4b>(rgba.rows-1-y,x);
            return .299f*pixel[0]+.587f*pixel[1]+.114f*pixel[2];
        };
        int x=cvFloor(p.x),y=cvFloor(p.y);
        float dx=p.x-x,dy=p.y-y;
        return (1-dy)*((1-dx)*at(x,y)+dx*at(x+1,y))+dy*((1-dx)*at(x,y+1)+dx*at(x+1,y+1));
    };
    std::vector<float> offsets;
    for(int i=0;i<9;i++) {
        const Point2f p=a+(b-a)*((i+.5f)/9);
        if(p.x<radius+1 || p.y<radius+1 || p.x>=rgba.cols-radius-1 || p.y>=rgba.rows-radius-1)continue;
        float shoulder=std::min(intensity(p-normal*radius),intensity(p+normal*radius));
        float mass=0,moment=0;
        int halfSteps=cvCeil(2*radius)-1;
        for(int j=-halfSteps;j<=halfSteps;j++) {
            float d=.5f*j;
            float weight=std::max(0.f,shoulder-intensity(p+normal*d)-3.f);
            mass+=weight;moment+=weight*d;
        }
        if(mass>6)offsets.push_back(moment/mass);
    }
    if(offsets.size()<5)return 0;
    float center=median(offsets);
    for(float& d:offsets)d=std::abs(d-center);
    return median(offsets)<.85f && std::abs(center)<radius*.6f ? center : 0;
}

// Search only across the expected gap. Both flanks must be Canny edges with opposed
// polarity, along the key direction, with a darker middle than either shoulder.
bool midpoint(const Field& f, Point2f p, Point2f n, Point2f tangent, float pitch, Hit& result) {
    const float gapMax=std::clamp(.22f*pitch,2.8f,5.5f), radius=std::min(13.f,pitch*.32f);
    int margin=cvCeil(radius+gapMax+4);
    if(p.x<margin || p.y<margin || p.x>=f.gray.cols-margin || p.y>=f.gray.rows-margin)return false;
    struct Side { float at, gradient; };
    std::vector<Side> sides;
    for(int i=-cvCeil(2*radius);i<=cvCeil(2*radius);++i) {
        Point2f q=p+n*(i*.5f);
        int x=cvRound(q.x), y=cvRound(q.y);
        if(!f.edge.at<uint8_t>(y,x))continue;
        Point2f d=Point2f(float(x),float(y))-p;
        float at=d.dot(n);
        if(!sides.empty() && std::abs(at-sides.back().at)<.05f)continue;
        Point2f grad(f.gx.at<int16_t>(y,x),f.gy.at<int16_t>(y,x));
        float across=grad.dot(n);
        if(std::abs(across)<8 || std::abs(grad.dot(tangent))>.82f*std::abs(across))continue;
        sides.push_back({at,across});
    }
    float best=0;
    for(auto a:sides) for(auto b:sides) {
        float width=b.at-a.at;
        if(a.gradient>=0 || b.gradient<=0 || width<.8f || width>gapMax)continue;
        float mid=(a.at+b.at)*.5f;
        float l=brightness(f.gray,p+n*(a.at-1.2f)), r=brightness(f.gray,p+n*(b.at+1.2f));
        float valley=std::min(l,r)-brightness(f.gray,p+n*mid);
        if(std::min(l,r)<28 || valley<3 || std::abs(l-r)>std::max(20.f,.30f*std::max(l,r)))continue;
        float score=std::min(-a.gradient,b.gradient)+valley-1.8f*std::abs(mid);
        if(score>best) { best=score; result.shift=mid; result.width=width; }
    }
    return best>0;
}

bool fit(const Field& f,Point2f a,Point2f b,Point2f pitch,Point2f& lo,Point2f& hi,float& gap,float& quality) {
    float len=cv::norm(b-a);
    if(len<7 || len>2000)return false;
    Point2f tangent=(b-a)/len, n(tangent.y,-tangent.x);
    if(n.dot(pitch)<0)n=-n;
    float scale=n.dot(pitch);
    if(scale<5 || scale>180)return false;
    std::vector<Hit> hits;
    for(int j=0;j<13;j++) {
        Hit h{(j+1)/14.f,0,0};
        if(midpoint(f,a+(b-a)*h.t,n,tangent,scale,h))hits.push_back(h);
    }
    if(hits.size()<6)return false;
    std::vector<float> slopes, intercepts;
    for(auto h:hits)for(auto k:hits)if(k.t-h.t>.24f)slopes.push_back((k.shift-h.shift)/(k.t-h.t));
    if(slopes.empty())return false;
    float slope=median(slopes);
    for(auto h:hits)intercepts.push_back(h.shift-h.t*slope);
    float intercept=median(intercepts),sum=0,st=0,sv=0,stt=0,stv=0,start=1,end=0;
    std::vector<float> widths;
    for(auto h:hits){
        if(std::abs(h.shift-intercept-h.t*slope)>std::clamp(.045f*scale,.85f,1.5f))continue;
        sum++;st+=h.t;sv+=h.shift;stt+=h.t*h.t;stv+=h.t*h.shift;
        widths.push_back(h.width);start=std::min(start,h.t);end=std::max(end,h.t);
    }
    if(sum<6 || sum<.7f*hits.size() || end-start<.48f)return false;
    slope=(sum*stv-st*sv)/(sum*stt-st*st);intercept=(sv-st*slope)/sum;
    if(std::abs(slope)>.21f*len || std::max(std::abs(intercept),std::abs(intercept+slope))>.35f*scale)return false;
    auto at=[&](float t){return a+(b-a)*t+n*(intercept+t*slope);};
    lo=at(start);hi=at(end);gap=median(widths);quality=std::min(.93f,.52f+.032f*sum);
    return true;
}
}

extern "C" int jam_canny_seams(const uint8_t* rgba,int width,int height,const float* features,int count,
                               float* lines,uint8_t* preview) {
    if(!rgba || !features || !lines || count<0 || count>256 || width<32 || height<32 || width>4096 || height>4096)return -1;
    try {
        float sx=std::min(1.f,512.f/width);
        cv::Size size(cvRound(width*sx),cvRound(height*sx));
        if(preview && (size.width!=width || size.height!=height))return -1;
        float sy=float(size.height)/height;
        cv::Mat reduced, rgb(height,width,CV_8UC4,const_cast<uint8_t*>(rgba));
        if(size==rgb.size())reduced=rgb; else cv::resize(rgb,reduced,size,0,0,cv::INTER_AREA);
        Field f; cv::Mat gray,blur;
        cv::cvtColor(reduced,gray,cv::COLOR_RGBA2GRAY);cv::flip(gray,f.gray,0);
        cv::GaussianBlur(f.gray,blur,cv::Size(3,3),.55);
        cv::Sobel(blur,f.gx,CV_16S,1,0);cv::Sobel(blur,f.gy,CV_16S,0,1);
        cv::Canny(f.gx,f.gy,f.edge,8,24,true);
        cv::Mat alpha;
        if(preview) { cv::Mat bottom; cv::extractChannel(reduced,bottom,3);cv::flip(bottom,alpha,0); }
        auto scaled=[&](float x,float y){return Point2f((x+.5f)*sx-.5f,(y+.5f)*sy-.5f);};
        auto original=[&](Point2f p){return Point2f((p.x+.5f)/sx-.5f,(p.y+.5f)/sy-.5f);};
        int accepted=0;
        for(int i=0;i<count;i++) {
            const float* m=features+10*i;
            if(m[8]!=0 || !std::all_of(m,m+8,[](float v){return std::isfinite(v) && std::abs(v)<1e6f;}))continue;
            Point2f lo,hi,pitch(m[4]*sx,m[5]*sy);float gap,quality;
            if(!fit(f,scaled(m[0],m[1]),scaled(m[2],m[3]),pitch,lo,hi,gap,quality))continue;
            Point2f a=original(lo), b=original(hi), chord=b-a, normal(chord.y,-chord.x);
            normal*=1.f/cv::norm(normal);
            if(normal.dot(Point2f(m[4],m[5]))<0)normal=-normal;
            if(size!=rgb.size()) {
                Point2f offset=normal*fullResolutionOffset(rgb,a,b,normal,gap/sx);
                a+=offset;b+=offset;
            }
            float* out=lines+8*i;
            if(out[7]>0) { // Preserve a conflicting native measurement for the multiview fitter.
                auto residual=[&](Point2f p){return std::abs(out[0]*p.x+out[1]*p.y-out[2]);};
                if(std::max(residual(a),residual(b))*sx>2.0f)continue;
                quality=std::max(quality,out[7]);
            }
            out[0]=normal.x;out[1]=normal.y;out[2]=normal.dot(a);
            out[3]=a.x;out[4]=a.y;out[5]=b.x;out[6]=b.y;out[7]=quality;accepted++;
            if(preview) {
                cv::Point p(cvRound(16*lo.x),cvRound(16*lo.y)), q(cvRound(16*hi.x),cvRound(16*hi.y));
                cv::line(alpha,p,q,cv::Scalar(0),cvCeil(gap)+2,cv::LINE_8,4);
                cv::line(alpha,p,q,cv::Scalar(255),1,cv::LINE_AA,4);
            }
        }
        if(preview) {
            cv::Mat dest(height,width,CV_8UC4,preview), bottom;
            cv::flip(alpha,bottom,0);cv::insertChannel(bottom,dest,3);
        }
        return accepted;
    } catch(const cv::Exception&) {return -1;}
}
