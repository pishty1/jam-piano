// Small C ABI for the pinned pianoCV KeyNet model and CPU ONNX Runtime.
#include <onnxruntime_c_api.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#define EXPORT __attribute__((visibility("default")))

typedef struct {
    const OrtApi *ort;
    OrtEnv *env;
    OrtSession *session;
    OrtMemoryInfo *memory;
} KeyNet;

static int fail(const char *text, char *error, int capacity) {
    if (error && capacity > 0) snprintf(error, (size_t)capacity, "%s", text);
    return 0;
}

static void take_error(const OrtApi *ort, OrtStatus *status, char *error, int capacity) {
    fail(ort->GetErrorMessage(status), error, capacity);
    ort->ReleaseStatus(status);
}

EXPORT void jam_keynet_close(KeyNet *net) {
    if (!net) return;
    if (net->memory) net->ort->ReleaseMemoryInfo(net->memory);
    if (net->session) net->ort->ReleaseSession(net->session);
    if (net->env) net->ort->ReleaseEnv(net->env);
    free(net);
}

EXPORT KeyNet *jam_keynet_open(const uint8_t *model, int length, char *error, int capacity) {
    const OrtApi *ort = OrtGetApiBase()->GetApi(ORT_API_VERSION);
    if (!ort || !model || length <= 0) {
        fail("Missing model or incompatible ONNX Runtime.", error, capacity);
        return NULL;
    }
    KeyNet *net = calloc(1, sizeof(*net));
    if (!net) { fail("Cannot allocate KeyNet state.", error, capacity); return NULL; }
    net->ort = ort;
    OrtSessionOptions *options = NULL;
    OrtStatus *s = ort->CreateEnv(ORT_LOGGING_LEVEL_ERROR, "JamKeyNet", &net->env);
    if (!s) s = ort->CreateSessionOptions(&options);
    if (!s) s = ort->SetIntraOpNumThreads(options, 3);
    if (!s) s = ort->AddSessionConfigEntry(options, "session.intra_op.allow_spinning", "0");
    if (!s) s = ort->SetSessionGraphOptimizationLevel(options, ORT_ENABLE_ALL);
    if (!s) s = ort->CreateSessionFromArray(net->env, model, (size_t)length, options, &net->session);
    if (options) ort->ReleaseSessionOptions(options);
    if (!s) s = ort->CreateCpuMemoryInfo(OrtArenaAllocator, OrtMemTypeDefault, &net->memory);
    if (s) {
        take_error(ort, s, error, capacity);
        jam_keynet_close(net);
        return NULL;
    }
    return net;
}

static int copy_tensor(const OrtApi *ort, OrtValue *value, float *dest, size_t expected,
                       int width, int height, char *error, int capacity) {
    OrtTensorTypeAndShapeInfo *info = NULL;
    OrtStatus *s = ort->GetTensorTypeAndShape(value, &info);
    ONNXTensorElementDataType type = ONNX_TENSOR_ELEMENT_DATA_TYPE_UNDEFINED;
    size_t count = 0, rank = 0;
    int64_t dims[4] = {0};
    if (!s) s = ort->GetTensorShapeElementCount(info, &count);
    if (!s) s = ort->GetTensorElementType(info, &type);
    if (!s && width > 0) s = ort->GetDimensionsCount(info, &rank);
    if (!s && width > 0 && rank == 4) s = ort->GetDimensions(info, dims, 4);
    if (info) ort->ReleaseTensorTypeAndShapeInfo(info);
    if (s) { take_error(ort, s, error, capacity); return 0; }
    if (type != ONNX_TENSOR_ELEMENT_DATA_TYPE_FLOAT || count != expected ||
        (width > 0 && (rank != 4 || dims[0] != 1 || dims[1] != 12 ||
                       dims[2] != height/2 || dims[3] != width/2))) {
        return fail("Unexpected KeyNet output type or dimensions.", error, capacity);
    }
    void *data = NULL;
    s = ort->GetTensorMutableData(value, &data);
    if (s) { take_error(ort, s, error, capacity); return 0; }
    memcpy(dest, data, expected * sizeof(float));
    return 1;
}

EXPORT int jam_keynet_run(KeyNet *net, float *rgb, int width, int height,
                          float *heat, int heat_count, float *presence, char *error, int capacity) {
    size_t plane = (size_t)width * height;
    if (!net || !rgb || !heat || !presence || width <= 0 || height <= 0 ||
        width % 32 || height % 32 || width > 2048 || height > 2048 ||
        heat_count != (int)(12 * (plane / 4))) {
        return fail("Invalid KeyNet input/output dimensions.", error, capacity);
    }
    const OrtApi *ort = net->ort;
    const int64_t shape[] = {1, 3, height, width};
    OrtValue *input = NULL, *outputs[2] = {NULL, NULL};
    const char *inputs[] = {"image"}, *names[] = {"heatmaps", "presence"};
    OrtStatus *s = ort->CreateTensorWithDataAsOrtValue(net->memory, rgb, 3 * plane * sizeof(float),
                                shape, 4, ONNX_TENSOR_ELEMENT_DATA_TYPE_FLOAT, &input);
    if (!s) s = ort->Run(net->session, NULL, inputs, (const OrtValue * const *)&input, 1, names, 2, outputs);
    int ok = 0;
    if (s) take_error(ort, s, error, capacity);
    else ok = copy_tensor(ort, outputs[0], heat, (size_t)heat_count, width, height, error, capacity)
           && copy_tensor(ort, outputs[1], presence, 1, 0, 0, error, capacity);
    if (input) ort->ReleaseValue(input);
    for (int i = 0; i < 2; i++) if (outputs[i]) ort->ReleaseValue(outputs[i]);
    return ok;
}

// TEED uses its own session. Both tensors use the bottom-up camera row order.
EXPORT int jam_teed_edges(KeyNet *net, uint8_t *rgba, uint8_t *edges, int width, int height,
                          char *error, int capacity) {
    if (!net || !rgba || !edges || width != 512 || height != 384)
        return fail("Invalid TEED preview input.", error, capacity);
    const OrtApi *ort = net->ort;
    int64_t input_shape[] = {height, width, 4}, output_shape[] = {height, width};
    OrtValue *input = NULL, *output = NULL;
    const char *input_name = "rgba", *output_name = "edges";
    size_t count = (size_t)width * height;
    OrtStatus *s = ort->CreateTensorWithDataAsOrtValue(net->memory, rgba, count*4,
        input_shape, 3, ONNX_TENSOR_ELEMENT_DATA_TYPE_UINT8, &input);
    if (!s) s = ort->CreateTensorWithDataAsOrtValue(net->memory, edges, count,
        output_shape, 2, ONNX_TENSOR_ELEMENT_DATA_TYPE_UINT8, &output);
    if (!s) s = ort->Run(net->session, NULL, &input_name, (const OrtValue *const *)&input, 1,
        &output_name, 1, &output);
    int ok = s == NULL;
    if (s) take_error(ort, s, error, capacity);
    if (input) ort->ReleaseValue(input);
    if (output) ort->ReleaseValue(output);
    return ok;
}

// Distilled per-key model from sam2. Each row in features is the observed left,
// right and front of that note on the rectified white plane (pitch, pitch, depth).
#include <math.h>
enum { patch_w = 48, patch_h = 80, patch_area = patch_w * patch_h };
static float median_edge(const float *s, int kind, int black, float center) {
    float values[16];
    int count=0;
    for (int j=0; j<11; ++j) {
        // Scan the exposed white playing surface and the middle of each black shaft.
        int row=black ? 24+j : 52+j;
        int column=19+j;
        int length=kind==2 ? patch_h : patch_w;
        int direction=kind==1 ? -1 : 1;
        int begin=direction>0 ? 0 : length-1;
        if (kind==2) { direction=-1; begin=length-1; }
        for(int k=begin; k+direction>=0 && k+direction<length; k+=direction) {
            int i=kind==2 ? k*patch_w+column : row*patch_w+k;
            int step=direction*(kind==2 ? patch_w : 1);
            if(s[i]>0 || s[i+step]<=0) continue;
            float crossing=k + direction*(-s[i])/(s[i+step]-s[i]);
            float pos=kind==2 ? .5f-(crossing-39.5f)/60.f : (crossing-23.5f)/20.f;
            float nominal=kind==2 ? (black ? .36f : 0.f) : (kind==0 ? -1.f : 1.f)*(black ? .28f : .5f);
            if(fabsf(pos-nominal)>.40f) continue;
            int at=count++;
            while(at>0 && values[at-1]>pos){ values[at]=values[at-1]; --at; }
            values[at]=pos;
            break;
        }
    }
    if(count<7 || values[3*count/4]-values[count/4]>(kind==2?.09f:.15f)) return NAN;
    return values[count/2]+(kind==2 ? 0.f : center);
}

// Paint the highest positive logit from accepted patches into one camera-space
// key-ID image. Coordinates use the bottom-up camera convention of the live rig.
static void paint_key(const float *scores, int key, float center, const float *m,
                      int w,int h,int ow,int oh,uint8_t *ids,float *best) {
    float xmin=ow, xmax=0, ymin=oh, ymax=0;
    for(int corner=0;corner<4;corner++){
        float x=center+((corner&1)?23.5f:-23.5f)/20.f;
        float z=.5f+((corner&2)?39.5f:-39.5f)/60.f;
        float d=m[6]*x+m[7]*z+m[8];
        if(!(d>.001f))return;
        float u=((m[0]*x+m[1]*z+m[2])/d+.5f)*ow/w-.5f;
        float v=((m[3]*x+m[4]*z+m[5])/d+.5f)*oh/h-.5f;
        xmin=fminf(xmin,u);xmax=fmaxf(xmax,u);ymin=fminf(ymin,v);ymax=fmaxf(ymax,v);
    }
    int x0=(int)floorf(fmaxf(0,xmin)),x1=(int)ceilf(fminf(ow-1,xmax));
    int y0=(int)floorf(fmaxf(0,ymin)),y1=(int)ceilf(fminf(oh-1,ymax));
    for(int row=y0;row<=y1;row++){
        float v=(row+.5f)*h/oh-.5f;
        float c=m[3]-v*m[6],d=m[4]-v*m[7],f=v*m[8]-m[5];
        for(int col=x0;col<=x1;col++){
            float u=(col+.5f)*w/ow-.5f;
            float a=m[0]-u*m[6],b=m[1]-u*m[7],e=u*m[8]-m[2],det=a*d-b*c;
            if(fabsf(det)<1e-7f)continue;
            float x=23.5f+20.f*((e*d-b*f)/det-center);
            float y=39.5f-60.f*((a*f-e*c)/det-.5f);
            if(!(x>=0 && x<patch_w-1 && y>=0 && y<patch_h-1))continue;
            int ix=(int)x, iy=(int)y, off=row*ow+col;
            const float *p=scores+iy*patch_w+ix;
            float dx=x-ix,dy=y-iy;
            float low=p[0]+dx*(p[1]-p[0]), high=p[patch_w]+dx*(p[patch_w+1]-p[patch_w]);
            float score=low+dy*(high-low);
            if(score>best[off]){best[off]=score;ids[off]=(uint8_t)(key+1);}
        }
    }
}

static int key_mask_image(KeyNet *net, const uint8_t *rgba, int w, int h, const float *matrix,
    const float *centers, const int8_t *priors, const uint8_t *black, int keys,
    float *features, uint8_t *ids,int ow,int oh,char *error,int capacity,int raw) {
    if(!net || !rgba || !matrix || !centers || !priors || !black || !features ||
       w<16 || h<16 || w>4096 || h>4096 || keys<1 || keys>88)
        return fail("Invalid calibrated key patches",error,capacity);
    if(ids && (ow<1 || oh<1 || ow>4096 || oh>4096))return fail("Invalid mask image dimensions",error,capacity);
    if(ids)memset(ids,0,(size_t)ow*oh);
    int indices[88], count=0;
    for(int key=0;key<keys;++key){
        for(int i=0;i<3;++i)features[key*3+i]=NAN;
        int visible=1;
        for(int corner=0;corner<4;++corner){
            float x=centers[key]+((corner&1)?.45f:-.45f), z=(corner&2)?1.f:0.f;
            float d=matrix[6]*x+matrix[7]*z+matrix[8];
            float u=(matrix[0]*x+matrix[1]*z+matrix[2])/d,v=(matrix[3]*x+matrix[4]*z+matrix[5])/d;
            visible &= d>.04f && u>=1 && u<w-1 && v>=1 && v<h-1;
        }
        if(visible)indices[count++]=key;
    }
    if(!count)return 1;
    size_t plane=(size_t)count*patch_area;
    float *batch=malloc(3*plane*sizeof(*batch));
    if(!batch)return fail("Cannot allocate key patches",error,capacity);
    float *logits=batch+2*plane;
    for(int n=0;n<count;++n){
        int key=indices[n];
        float *dst=batch+n*2*patch_area;
        for(int y=0;y<patch_h;++y)for(int x=0;x<patch_w;++x){
            float a=centers[key]+(x-23.5f)/20.f, b=.5f-(y-39.5f)/60.f;
            float d=matrix[6]*a+matrix[7]*b+matrix[8];
            float u=(matrix[0]*a+matrix[1]*b+matrix[2])/d,v=(matrix[3]*a+matrix[4]*b+matrix[5])/d;
            int i=y*patch_w+x;
            float gray=0;
            if(d>.04f && u>=0 && u<w-1 && v>=0 && v<h-1){
                int ix=(int)u,iy=(int)v;
                for(int yy=0;yy<2;++yy)for(int xx=0;xx<2;++xx){
                    const uint8_t *p=rgba+4*((iy+yy)*w+ix+xx);
                    float l=(float)((77*p[0]+150*p[1]+29*p[2]+128)>>8);
                    gray+=l*(xx?u-ix:1-(u-ix))*(yy?v-iy:1-(v-iy));
                }
            }
            dst[i]=roundf(gray)/255.f; dst[patch_area+i]=priors[key*patch_area+i];
        }
    }
    OrtValue *in=NULL,*out=NULL;
    const char *iname="keys",*oname="logits";
    const int64_t ishape[]={count,2,patch_h,patch_w},oshape[]={count,1,patch_h,patch_w};
    OrtStatus *s=net->ort->CreateTensorWithDataAsOrtValue(net->memory,batch,2*plane*sizeof(float),ishape,4,ONNX_TENSOR_ELEMENT_DATA_TYPE_FLOAT,&in);
    if(!s)s=net->ort->CreateTensorWithDataAsOrtValue(net->memory,logits,plane*sizeof(float),oshape,4,ONNX_TENSOR_ELEMENT_DATA_TYPE_FLOAT,&out);
    if(!s)s=net->ort->Run(net->session,NULL,&iname,(const OrtValue *const *)&in,1,&oname,1,&out);
    int accepted=0;
    float *best=ids && !s?calloc((size_t)ow*oh,sizeof(float)):NULL;
    if(!s && (!ids || best))for(int n=0;n<count;++n){
        int key=indices[n],support=0,core=0;
        const float *scores=logits+n*patch_area;
        for(int i=0;i<patch_area;++i)if(priors[key*patch_area+i]){
            ++core; support+=scores[i]>0;
        }
        if(raw || (core && support>=.45f*core)){
            ++accepted;
            if(!raw)for(int k=0;k<3;++k)features[3*key+k]=median_edge(scores,k,black[key],centers[key]);
            if(ids)paint_key(scores,key,centers[key],matrix,w,h,ow,oh,ids,best);
        }
    }
    int ok=s==NULL && (!ids || best!=NULL);
    if(ids && !best && !s)fail("Cannot allocate mask image",error,capacity);
    free(best);
    if(s)take_error(net->ort,s,error,capacity);
    if(out)net->ort->ReleaseValue(out);
    if(in)net->ort->ReleaseValue(in);
    free(batch);
    return ok?1+accepted:0;
}

EXPORT int jam_piano_key_mask_image(KeyNet *net, const uint8_t *rgba, int w, int h, const float *matrix,
    const float *centers, const int8_t *priors, const uint8_t *black, int keys,
    float *features, uint8_t *ids,int ow,int oh,char *error,int capacity) {
    return key_mask_image(net,rgba,w,h,matrix,centers,priors,black,keys,features,ids,ow,oh,error,capacity,0);
}
EXPORT int jam_raw_key_mask_image(KeyNet *net, const uint8_t *rgba, int w, int h, const float *matrix,
    const float *centers, const int8_t *priors, const uint8_t *black, int keys,
    float *features, uint8_t *ids,int ow,int oh,char *error,int capacity) {
    return key_mask_image(net,rgba,w,h,matrix,centers,priors,black,keys,features,ids,ow,oh,error,capacity,1);
}

// Feature-only ABI for existing replay clients.
EXPORT int jam_piano_key_masks(KeyNet *net,const uint8_t *rgba,int w,int h,const float *matrix,
    const float *centers,const int8_t *priors,const uint8_t *black,int keys,float *features,char *error,int capacity) {
    return jam_piano_key_mask_image(net,rgba,w,h,matrix,centers,priors,black,keys,features,NULL,0,0,error,capacity)!=0;
}
