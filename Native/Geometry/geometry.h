#pragma once
#include <stdint.h>
#ifdef __cplusplus
extern "C" {
#endif
#define JAM_EXPORT __attribute__((visibility("default")))
// Raw RGBA rows bottom-up. All image coordinates and camera intrinsics are top-left.
// Quads follow low-nose, high-nose, high-rear, low-rear. Observation triples x,y,confidence.
// Nose points describe the outer silhouette. They need not be on the raised top plane.
JAM_EXPORT int jam_geometry_detect(const uint8_t*, int width, int height, const float* projectedQuads,
    const int* midi, int keys, float* observed, float* stats);
JAM_EXPORT int jam_geometry_fit(const uint8_t*, int width, int height, const float* intrinsics4,
    const float* seed12, const float* blackXYZ, const int* midi, int keys,
    float* pose12, float* observed, float* stats);
JAM_EXPORT int jam_geometry_fit_lines(const uint8_t*, int width, int height, const float* intrinsics4,
    const float* seed12, const float* blackXYZ, const int* midi, int keys,
    float* pose12, float* observed, float* stats, float* lines);
JAM_EXPORT int jam_geometry_compare(const uint8_t*, int width, int height, const float* intrinsics4,
    const float* seed12, const float* candidate12, const float* blackXYZ, const int* midi, int keys, float* stats);
// Features [Axy,Bxy,pitchXY,positiveXY,kind,whiteSlot]; kind 0 seam, 1 top-front lip.
// Lines [nx,ny,c,Axy,Bxy,confidence]: n·pixel=c. Missing lines have zero confidence.
JAM_EXPORT int jam_geometry_white(const uint8_t*, int width, int height, const float* features, int count, float* lines);
// Replace supported white seam rows with measured midlines. Other rows retain their input values.
// Optional preview points to a reduced bottom-up RGBA buffer with the ordinary Canny mask in alpha.
JAM_EXPORT int jam_canny_seams(const uint8_t*, int width, int height, const float* features, int count,
    float* lines, uint8_t* preview);
#ifdef __cplusplus
}
#endif
