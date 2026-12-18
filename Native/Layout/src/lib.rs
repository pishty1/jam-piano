//! C ABI for the pinned pianoCV KeyNet geometry. Points in the public interface are
//! raw-frame pixel centres with the origin at the bottom left, as in Unity.
#![allow(clippy::needless_range_loop)]

#[path = "core/decode.rs"]
pub mod decode;
#[path = "core/depth.rs"]
pub mod depth;
#[path = "core/fit.rs"]
pub mod fit;
#[path = "core/geom.rs"]
pub mod geom;
#[path = "core/input.rs"]
pub mod input;
#[path = "core/keys.rs"]
pub mod keys;
#[path = "core/lens.rs"]
pub mod lens;
#[path = "core/lift.rs"]
pub mod lift;
#[path = "core/session.rs"]
pub mod session;
#[path = "core/track.rs"]
pub mod track;
#[cfg(test)]
#[path = "core/tests.rs"]
mod upstream_tests;

use decode::{decode_heatmaps, Peaks};
use fit::{fit_keyboard, Fit};
use geom::{apply_homography, is_mirrored_quad, Point, Size};
use input::{crop_input, fractions_to_pixels, Pixels};
use keys::Phase;
use lens::straighten_peaks;
use lift::{estimate_lift, key_outlines, KeyOutline};
use session::{CropRequest, Session};
use std::{ptr, slice};
use track::ModelFrame;

const MAX_KEYS: usize = 128;
const MAX_VERTICES: usize = 8;
const MAX_LANDMARKS: usize = 256;

pub struct Layout {
    session: Session,
    pending: Option<(Size, CropRequest)>,
    observed: Option<(Size, Peaks)>,
}

#[repr(C)]
#[derive(Default)]
pub struct Summary {
    tracked: i32,
    fresh: i32,
    whole: i32,
    whites: i32,
    phase: i32,
    num_keys: i32,
    gap_count: i32,
    black_low_count: i32,
    black_high_count: i32,
    has_black_lift: i32,
    pub presence: f32,
    explained: f32,
    error_pixels: f32,
    confidence: f32,
    black_depth: f32,
}

#[no_mangle]
pub extern "C" fn jam_layout_create() -> *mut Layout {
    Box::into_raw(Box::new(Layout {
        session: Session::new(false),
        pending: None,
        observed: None,
    }))
}

/// All pointer arguments in this module belong to one managed caller. Each handle is
/// confined to its worker, and no input or output array is retained after the call.
#[no_mangle]
pub unsafe extern "C" fn jam_layout_free(handle: *mut Layout) {
    if !handle.is_null() {
        drop(Box::from_raw(handle));
    }
}

#[no_mangle]
pub unsafe extern "C" fn jam_layout_plan(
    handle: *mut Layout,
    w: i32,
    h: i32,
    nw: *mut i32,
    nh: *mut i32,
) -> i32 {
    let Some(layout) = handle.as_mut() else {
        return 0;
    };
    if w < 2 || h < 2 || w > 8192 || h > 8192 || nw.is_null() || nh.is_null() {
        return 0;
    }
    let size = Size {
        width: f64::from(w),
        height: f64::from(h),
    };
    let crop = layout.session.next_crop(size);
    layout.observed = None;
    *nw = crop.width as i32;
    *nh = crop.height as i32;
    layout.pending = Some((size, crop));
    1
}

#[no_mangle]
pub unsafe extern "C" fn jam_layout_prepare(
    handle: *mut Layout,
    rgba: *const u8,
    pixels_len: i32,
    chw: *mut f32,
    chw_len: i32,
) -> i32 {
    let Some((size, crop)) = handle.as_ref().and_then(|s| s.pending.as_ref()) else {
        return 0;
    };
    let (w, h) = (size.width as usize, size.height as usize);
    if rgba.is_null()
        || chw.is_null()
        || pixels_len != (w * h) as i32
        || chw_len != (3 * crop.width * crop.height) as i32
    {
        return 0;
    }
    let mut matrix = fractions_to_pixels(&crop.matrix, size.width, size.height);
    // Ybottom = (height - 1) - Ytop for zero-based pixel centres. Apply the row
    // transform to the homography, avoiding a copy/vertical flip of the full camera frame.
    for i in 0..3 {
        matrix[3 + i] = (size.height - 1.0) * matrix[6 + i] - matrix[3 + i];
    }
    let input = crop_input(
        &Pixels {
            rgba: slice::from_raw_parts(rgba, 4 * w * h),
            width: w,
            height: h,
        },
        &matrix,
        crop.width,
        crop.height,
    );
    ptr::copy_nonoverlapping(input.as_ptr(), chw, input.len());
    1
}

fn pitch_class(phase: Phase) -> i32 {
    match phase {
        Phase::C => 0,
        Phase::D => 2,
        Phase::E => 4,
        Phase::F => 5,
        Phase::G => 7,
        Phase::A => 9,
        Phase::B => 11,
    }
}
fn seen(xy: Point, size: Size) -> [f32; 2] {
    [
        (xy.x * size.width) as f32,
        (size.height - 1.0 - xy.y * size.height) as f32,
    ]
}

fn inside_frame(quad: &[Point; 4], size: Size) -> bool {
    let margin_x = 2.0 / size.width;
    let margin_y = 2.0 / size.height;
    quad.iter()
        .all(|p| p.x >= margin_x && p.x < 1.0 - margin_x && p.y >= margin_y && p.y < 1.0 - margin_y)
}

fn whole_board(fit: &Fit, size: Size) -> bool {
    fit.both_ends
        && fit.beyond_ends <= 2
        && fit.gap_spacing.is_some_and(|s| (s - 1.0).abs() < 0.08)
        && !is_mirrored_quad(&fit.quad)
        && inside_frame(&fit.quad.map(|p| fit.lens.bend(p)), size)
}

// The upstream white-key bars cover the entire strip under their flanking black
// keys. Return the white face's actual L/T outline for point picking and overlays.
fn key_polygon(keys: &[KeyOutline], index: usize, fit: &Fit) -> Vec<Point> {
    let key = &keys[index];
    if key.black {
        return key.top.to_vec();
    }
    let left = index
        .checked_sub(1)
        .and_then(|i| keys.get(i))
        .filter(|k| k.black);
    let right = keys.get(index + 1).filter(|k| k.black);
    let lo = left.map_or(key.from, |b| b.to.max(key.from));
    let hi = right.map_or(key.to, |b| b.from.min(key.to));
    let mut face = vec![(lo, 0.0), (hi, 0.0)];
    if hi < key.to {
        face.extend([(hi, fit.black_depth), (key.to, fit.black_depth)]);
    }
    face.extend([(key.to, 1.0), (key.from, 1.0)]);
    if lo > key.from {
        face.extend([(key.from, fit.black_depth), (lo, fit.black_depth)]);
    }
    face.into_iter()
        .map(|(x, y)| fit.lens.bend(apply_homography(&fit.homography, x, y)))
        .collect()
}

#[no_mangle]
pub unsafe extern "C" fn jam_layout_decode(
    handle: *mut Layout,
    heats: *const f32,
    heat_len: i32,
    presence: f32,
    timestamp_ms: f64,
    info: *mut Summary,
    corners: *mut f32,
    key_info: *mut i32,
    vertices: *mut f32,
    peak_corners: *mut f32,
    landmarks: *mut f32,
) -> i32 {
    let Some(layout) = handle.as_mut() else {
        return 0;
    };
    let Some((size, crop)) = layout.pending.take() else {
        return 0;
    };
    if heats.is_null()
        || info.is_null()
        || corners.is_null()
        || key_info.is_null()
        || vertices.is_null()
        || peak_corners.is_null()
        || landmarks.is_null()
        || heat_len != (12 * (crop.width / 2) * (crop.height / 2)) as i32
        || !presence.is_finite()
        || !timestamp_ms.is_finite()
    {
        return 0;
    }
    let heats = slice::from_raw_parts(heats, heat_len as usize);
    if heats.iter().any(|x| !x.is_finite()) {
        return 0;
    }
    let peaks = decode_heatmaps(heats, crop.width, crop.height, &crop.matrix, None);
    let frame = ModelFrame {
        presence: f64::from(presence),
        peaks,
    };
    let mut out = Summary {
        phase: -1,
        presence,
        gap_count: frame.peaks.gaps.len().min(MAX_LANDMARKS) as i32,
        black_low_count: frame.peaks.black_low.len().min(MAX_LANDMARKS) as i32,
        black_high_count: frame.peaks.black_high.len().min(MAX_LANDMARKS) as i32,
        ..Default::default()
    };
    let raw_corners = slice::from_raw_parts_mut(peak_corners, 12);
    raw_corners.fill(0.0);
    for (i, source) in [3, 2, 1, 0].iter().enumerate() {
        if let Some(p) = frame.peaks.corners[*source] {
            let [x, y] = seen(p.point(), size);
            raw_corners[i * 3..i * 3 + 3].copy_from_slice(&[x, y, p.score as f32]);
        }
    }
    let raw_points = slice::from_raw_parts_mut(landmarks, 3 * MAX_LANDMARKS * 2);
    for (channel, points) in [
        &frame.peaks.gaps,
        &frame.peaks.black_low,
        &frame.peaks.black_high,
    ]
    .iter()
    .enumerate()
    {
        for (i, p) in points.iter().take(MAX_LANDMARKS).enumerate() {
            let at = (channel * MAX_LANDMARKS + i) * 2;
            raw_points[at..at + 2].copy_from_slice(&seen(p.point(), size));
        }
    }
    let step = layout.session.step(&frame, size, timestamp_ms);
    if let Some(tracked) = step.fit {
        out.tracked = 1;
        // The upstream tracker deliberately holds prior geometry for up to 15 misses.
        // A moving headset must never lift such a prediction through a new camera pose.
        // Refit to this exposure and return its actual unsmoothed projection and residual.
        let straight = straighten_peaks(&frame.peaks, &tracked.lens);
        if let Some(mut fresh) = (presence >= 0.6)
            .then(|| {
                fit_keyboard(
                    &straight,
                    Some(tracked.lock()),
                    size,
                    Some(&tracked),
                    tracked.black_depth,
                )
            })
            .flatten()
        {
            fresh.lens = tracked.lens;
            fresh.lift = estimate_lift(&straight, &fresh, size);
            out.has_black_lift = fresh.lift.is_some() as i32;
            let quad = fresh.quad.map(|p| fresh.lens.bend(p));
            out.fresh = 1;
            out.whole = whole_board(&fresh, size) as i32;
            out.whites = fresh.white_keys as i32;
            out.phase = pitch_class(fresh.phase);
            out.explained = fresh.explained as f32;
            out.error_pixels = fresh.reprojection_error as f32;
            out.black_depth = fresh.black_depth as f32;
            out.confidence = presence * out.explained.clamp(0.0, 1.0);
            let corners = slice::from_raw_parts_mut(corners, 8);
            for (i, q) in [3, 2, 1, 0].iter().enumerate() {
                corners[2 * i..2 * i + 2].copy_from_slice(&seen(quad[*q], size));
            }
            let outlines = key_outlines(&fresh);
            let metadata = slice::from_raw_parts_mut(key_info, MAX_KEYS * 3);
            let xy = slice::from_raw_parts_mut(vertices, MAX_KEYS * MAX_VERTICES * 2);
            for (i, key) in outlines.iter().take(MAX_KEYS).enumerate() {
                let polygon = key_polygon(&outlines, i, &fresh);
                let n = polygon.len().min(MAX_VERTICES);
                metadata[i * 3..i * 3 + 3].copy_from_slice(&[
                    key.semitone,
                    key.black as i32,
                    n as i32,
                ]);
                for (j, p) in polygon.iter().take(n).enumerate() {
                    let at = (i * MAX_VERTICES + j) * 2;
                    xy[at..at + 2].copy_from_slice(&seen(*p, size));
                }
            }
            out.num_keys = outlines.len().min(MAX_KEYS) as i32;
        }
    }
    *info = out;
    layout.observed = Some((size, frame.peaks));
    1
}

/// Raw per-channel observations from the last successfully decoded exposure. Each
/// channel is a list of independent local heatmap maxima, not matched pairs of keys.
/// Coordinates and scores are returned even when the temporal tracker has no fit.
#[no_mangle]
pub unsafe extern "C" fn jam_layout_landmarks(
    handle: *const Layout,
    counts: *mut i32,
    count_len: i32,
    points: *mut f32,
    point_len: i32,
) -> i32 {
    const CHANNELS: usize = 8;
    if counts.is_null()
        || points.is_null()
        || count_len != CHANNELS as i32
        || point_len != (CHANNELS * MAX_LANDMARKS * 3) as i32
    {
        return 0;
    }
    let Some((size, peaks)) = handle.as_ref().and_then(|s| s.observed.as_ref()) else {
        return 0;
    };
    let counts = slice::from_raw_parts_mut(counts, CHANNELS);
    let points = slice::from_raw_parts_mut(points, CHANNELS * MAX_LANDMARKS * 3);
    let channels = [
        &peaks.gaps,
        &peaks.black_low,
        &peaks.black_high,
        &peaks.black_top_low,
        &peaks.black_top_high,
        &peaks.back_gaps,
        &peaks.black_back_low,
        &peaks.black_back_high,
    ];
    for (channel, found) in channels.into_iter().enumerate() {
        // A rotated tracking crop can include black padding outside the sensor. Its
        // apparent candidates cannot provide a physical observation along a camera ray.
        let visible = found.iter().filter(|p| {
            let [x, y] = seen(p.point(), *size);
            x >= 0.0 && y >= 0.0 && x <= size.width as f32 - 1.0 && y <= size.height as f32 - 1.0
        });
        let mut accepted: Vec<_> = visible.collect();
        if accepted.len() > MAX_LANDMARKS {
            accepted.select_nth_unstable_by(MAX_LANDMARKS, |a, b| b.score.total_cmp(&a.score));
            accepted.truncate(MAX_LANDMARKS);
        }
        counts[channel] = accepted.len() as i32;
        for (i, p) in accepted.into_iter().enumerate() {
            let [x, y] = seen(p.point(), *size);
            let at = (channel * MAX_LANDMARKS + i) * 3;
            points[at..at + 3].copy_from_slice(&[x, y, p.score as f32]);
        }
    }
    1
}

#[cfg(test)]
mod landmark_interface_tests {
    use super::*;

    #[test]
    fn each_scored_channel_is_from_this_exposure_in_camera_pixel_coordinates() {
        let mut counts = [0; 8];
        let mut xyz = vec![0.0; 8 * MAX_LANDMARKS * 3];
        let mut summary = Summary::default();
        let mut corners = [0.0; 8];
        let mut key_data = [0; MAX_KEYS * 3];
        let mut vertices = vec![0.0; MAX_KEYS * MAX_VERTICES * 2];
        let mut peak_corners = [0.0; 12];
        let mut original_landmarks = vec![0.0; 3 * MAX_LANDMARKS * 2];
        unsafe {
            let layout = jam_layout_create();
            for blank in [false, true] {
                let (mut w, mut h) = (0, 0);
                assert_eq!(jam_layout_plan(layout, 640, 480, &mut w, &mut h), 1);
                assert_eq!((w, h), (256, 256));
                assert_eq!(
                    jam_layout_landmarks(
                        layout,
                        counts.as_mut_ptr(),
                        8,
                        xyz.as_mut_ptr(),
                        xyz.len() as i32
                    ),
                    0
                );
                let mut heat = vec![0.0; 12 * 128 * 128];
                if !blank {
                    for channel in 4..12 {
                        let (x, y) = (channel * 2 + 14, channel * 3 + 9);
                        heat[channel * 128 * 128 + y * 128 + x] = 0.5 + channel as f32 * 0.025;
                    }
                }
                assert_eq!(
                    jam_layout_decode(
                        layout,
                        heat.as_ptr(),
                        heat.len() as i32,
                        0.1,
                        0.0,
                        &mut summary,
                        corners.as_mut_ptr(),
                        key_data.as_mut_ptr(),
                        vertices.as_mut_ptr(),
                        peak_corners.as_mut_ptr(),
                        original_landmarks.as_mut_ptr()
                    ),
                    1
                );
                assert_eq!(
                    jam_layout_landmarks(
                        layout,
                        counts.as_mut_ptr(),
                        8,
                        xyz.as_mut_ptr(),
                        xyz.len() as i32
                    ),
                    1
                );
                for i in 0..8 {
                    assert_eq!(counts[i], if blank { 0 } else { 1 });
                    if !blank {
                        let channel = i + 4;
                        let (x, y) = (channel * 2 + 14, channel * 3 + 9);
                        let at = i * MAX_LANDMARKS * 3;
                        assert!((xyz[at] - (2.0 * x as f32 + 0.5) * 640.0 / 256.0).abs() < 0.001);
                        assert!(
                            (xyz[at + 1] - (479.0 - (2.0 * y as f32 + 0.5) * 480.0 / 256.0)).abs()
                                < 0.001
                        );
                        assert_eq!(xyz[at + 2], 0.5 + channel as f32 * 0.025);
                    }
                }
            }
            jam_layout_free(layout);
        }
    }
}
