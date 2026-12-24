use std::cell::RefCell;
use std::collections::HashMap;
use std::path::PathBuf;
use std::rc::Rc;
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Arc, Condvar, Mutex};
use std::time::{Duration, Instant};

use anyrender::{AntiAliasing, Paint, PaintScene, RenderContext, ResourceId, Scene};
use blitz_dom::{CopyStyleGetters, Widget};
use blitz_dom::node::ComputedStyles;
use blitz_shell::{BlitzShellEvent, BlitzShellProxy};
use blitz_traits::node_id::NodeId;
use kurbo::{Affine, Rect};
use peniko::{Fill, ImageBrush, ImageSampler};
use windows::Win32::Foundation::GENERIC_READ;
use windows::Win32::Graphics::Imaging::*;
use windows::Win32::System::Com::{
    CLSCTX_INPROC_SERVER, COINIT_MULTITHREADED, CoCreateInstance, CoInitializeEx, CoUninitialize,
};
use windows::core::{HSTRING, Interface};

use crate::render::GpuImage;

const WORKERS: usize = 3;
const IDLE: Duration = Duration::from_secs(3);
const FADE: f64 = 0.18;

/// Sent to the window when decoded pictures are waiting.
pub struct PicturesReady;

struct Job {
    node: NodeId,
    path: PathBuf,
    size: (u32, u32),
    contain: bool,
    trim: bool,
    cancelled: Arc<AtomicBool>,
}

struct Decoded {
    image: GpuImage,
    tones: Tones,
}

#[derive(Default)]
struct Queue {
    jobs: Mutex<(Vec<Job>, usize)>,
    wake: Condvar,
    finished: Mutex<Vec<(NodeId, Option<Decoded>)>>,
}

/// Decodes pictures on a few short-lived threads, newest request first.
pub struct Pictures {
    root: PathBuf,
    proxy: BlitzShellProxy,
    queue: Arc<Queue>,
    ready: RefCell<HashMap<NodeId, GpuImage>>,
}

impl Pictures {
    pub fn new(root: PathBuf, proxy: BlitzShellProxy) -> Self {
        Self { root, proxy, queue: Arc::default(), ready: RefCell::default() }
    }

    fn request(&self, job: Job) {
        let mut jobs = self.queue.jobs.lock().unwrap();
        jobs.0.push(job);
        if jobs.1 < WORKERS {
            jobs.1 += 1;
            let (queue, proxy) = (self.queue.clone(), self.proxy.clone());
            std::thread::spawn(move || work(&queue, &proxy));
        }
        self.queue.wake.notify_one();
    }

    /// Takes over finished pictures and returns what their `load` events should say.
    pub fn collect(&self) -> Vec<(NodeId, String)> {
        let finished = std::mem::take(&mut *self.queue.finished.lock().unwrap());
        let mut ready = self.ready.borrow_mut();
        finished
            .into_iter()
            .filter_map(|(node, decoded)| {
                let Decoded { image, tones } = decoded?;
                let json = tones.json(image.width, image.height);
                ready.insert(node, image);
                Some((node, json))
            })
            .collect()
    }
}

fn work(queue: &Queue, proxy: &BlitzShellProxy) {
    unsafe {
        let _ = CoInitializeEx(None, COINIT_MULTITHREADED);
        let factory: Option<IWICImagingFactory> =
            CoCreateInstance(&CLSID_WICImagingFactory, None, CLSCTX_INPROC_SERVER).ok();
        loop {
            let mut jobs = queue.jobs.lock().unwrap();
            let job = loop {
                if let Some(job) = jobs.0.pop() {
                    break Some(job);
                }
                let (guard, timeout) = queue.wake.wait_timeout(jobs, IDLE).unwrap();
                jobs = guard;
                if timeout.timed_out() && jobs.0.is_empty() {
                    break None;
                }
            };
            let Some(job) = job else {
                jobs.1 -= 1;
                break;
            };
            drop(jobs);
            if job.cancelled.load(Ordering::Relaxed) {
                continue;
            }
            let decoded = factory.as_ref().and_then(|f| decode(f, &job).ok());
            let mut finished = queue.finished.lock().unwrap();
            finished.push((job.node, decoded));
            if finished.len() == 1 {
                proxy.send_event(BlitzShellEvent::embedder_event(PicturesReady));
            }
        }
        drop(factory);
        CoUninitialize();
    }
}

fn decode(factory: &IWICImagingFactory, job: &Job) -> windows::core::Result<Decoded> {
    let Job { path, size: target, contain, trim, .. } = job;
    unsafe {
        let decoder =
            factory.CreateDecoderFromFilename(&HSTRING::from(path.as_path()), None, GENERIC_READ, WICDecodeMetadataCacheOnDemand)?;
        let mut best: Option<(IWICBitmapFrameDecode, u32, u32)> = None;
        for index in 0..decoder.GetFrameCount()?.max(1) {
            let frame = decoder.GetFrame(index)?;
            let (mut width, mut height) = (0, 0);
            frame.GetSize(&mut width, &mut height)?;
            // An icon file holds several sizes: the smallest that still covers the target is the sharpest.
            let better = best.as_ref().is_none_or(|(_, w, _)| if *w < target.0 { width > *w } else { width >= target.0 && width < *w });
            if better {
                best = Some((frame, width, height));
            }
        }
        let (frame, mut width, mut height) = best.unwrap();
        let mut source: IWICBitmapSource = frame.cast()?;
        if *trim {
            source = factory.CreateBitmapFromSource(&as_pixels(factory, &source)?, WICBitmapCacheOnLoad)?.cast()?;
            if let Some(ink) = ink(&source, width, height)? {
                let clipper = factory.CreateBitmapClipper()?;
                clipper.Initialize(&source, &ink)?;
                (width, height) = (ink.Width as u32, ink.Height as u32);
                source = clipper.cast()?;
            }
        }
        let ratio = (target.0 as f64 / width as f64, target.1 as f64 / height as f64);
        let scale = if *contain { ratio.0.min(ratio.1) } else { ratio.0.max(ratio.1) }.min(1.0);
        let scaled = |v: u32| ((v as f64 * scale).round() as u32).max(1);
        let (out_width, out_height) = (scaled(width), scaled(height));
        if scale < 1.0 {
            let scaler = factory.CreateBitmapScaler()?;
            scaler.Initialize(&source, out_width, out_height, WICBitmapInterpolationModeHighQualityCubic)?;
            source = scaler.cast()?;
        }
        let mut pixels = vec![0u8; out_width as usize * out_height as usize * 4];
        as_pixels(factory, &source)?.CopyPixels(std::ptr::null(), out_width * 4, &mut pixels)?;
        let tones = Tones::of(&pixels, out_width as usize, out_height as usize);
        Ok(Decoded { image: GpuImage { width: out_width, height: out_height, bgra_premultiplied: pixels }, tones })
    }
}

unsafe fn as_pixels(factory: &IWICImagingFactory, source: &IWICBitmapSource) -> windows::core::Result<IWICFormatConverter> {
    unsafe {
        let converter = factory.CreateFormatConverter()?;
        converter.Initialize(source, &GUID_WICPixelFormat32bppPBGRA, WICBitmapDitherTypeNone, None, 0.0, WICBitmapPaletteTypeCustom)?;
        Ok(converter)
    }
}

/// The part of a picture that is not transparent margin.
unsafe fn ink(source: &IWICBitmapSource, width: u32, height: u32) -> windows::core::Result<Option<WICRect>> {
    let mut pixels = vec![0u8; width as usize * height as usize * 4];
    unsafe { source.CopyPixels(std::ptr::null(), width * 4, &mut pixels)? };
    let (mut left, mut top, mut right, mut bottom) = (width, height, 0, 0);
    for (y, row) in pixels.chunks_exact(width as usize * 4).enumerate() {
        let mut inked = row.chunks_exact(4).enumerate().filter(|(_, p)| p[3] > 12).map(|(x, _)| x as u32);
        let Some(first) = inked.next() else { continue };
        (left, right) = (left.min(first), right.max(inked.next_back().unwrap_or(first) + 1));
        (top, bottom) = (top.min(y as u32), y as u32 + 1);
    }
    Ok((right > left).then(|| WICRect {
        X: left as i32,
        Y: top as i32,
        Width: (right - left) as i32,
        Height: (bottom - top) as i32,
    }))
}

/// What the interface needs to know about a picture to put text and icons on it.
struct Tones {
    accent: [u8; 3],
    top: f32,
    corner: f32,
}

impl Tones {
    fn of(pixels: &[u8], width: usize, height: usize) -> Self {
        let step = (width * height / 6000).max(1);
        let mut hues = [[0f32; 4]; 24];
        let (mut top, mut corner) = ((0f32, 0f32), (0f32, 0f32));
        for index in (0..width * height).step_by(step) {
            let p = &pixels[index * 4..index * 4 + 4];
            let [b, g, r] = [p[0], p[1], p[2]].map(|v| v as f32 / 255.0);
            let (x, y) = (index % width, index / width);
            let light = 0.2126 * r + 0.7152 * g + 0.0722 * b;
            if y * 100 < height * 14 {
                top = (top.0 + light, top.1 + 1.0);
            }
            if x * 100 > width * 88 && y * 100 > height * 70 {
                corner = (corner.0 + light, corner.1 + 1.0);
            }
            let (max, min) = (r.max(g).max(b), r.min(g).min(b));
            let chroma = max - min;
            if chroma < 0.08 {
                continue;
            }
            let hue = if max == r {
                ((g - b) / chroma).rem_euclid(6.0)
            } else if max == g {
                (b - r) / chroma + 2.0
            } else {
                (r - g) / chroma + 4.0
            };
            let bin = &mut hues[(hue * 4.0) as usize % 24];
            let weight = chroma * max;
            *bin = [bin[0] + r * weight, bin[1] + g * weight, bin[2] + b * weight, bin[3] + weight];
        }
        let strongest = hues.iter().max_by(|a, b| a[3].total_cmp(&b[3])).unwrap();
        let accent = if strongest[3] > 0.0 {
            let color = [strongest[0], strongest[1], strongest[2]].map(|v| v / strongest[3]);
            let peak = color.iter().fold(0f32, |a, b| a.max(*b)).max(0.01);
            let lift = (0.78 / peak).max(1.0);
            color.map(|v| ((v * lift).min(1.0) * 255.0) as u8)
        } else {
            [190, 190, 190]
        };
        Self { accent, top: top.0 / top.1.max(1.0), corner: corner.0 / corner.1.max(1.0) }
    }

    fn json(&self, width: u32, height: u32) -> String {
        let [r, g, b] = self.accent;
        format!(
            "{{\"width\":{width},\"height\":{height},\"accent\":\"#{r:02x}{g:02x}{b:02x}\",\"top\":{:.3},\"corner\":{:.3}}}",
            self.top, self.corner
        )
    }
}

/// An `<img>` that is decoded at the size it is shown and freed with its element.
pub struct Picture {
    pictures: Rc<Pictures>,
    node: NodeId,
    source: Option<PathBuf>,
    trim: bool,
    requested: Option<((u32, u32), Arc<AtomicBool>)>,
    shown: Option<(ResourceId, u32, u32)>,
    shown_at: Option<Instant>,
}

impl Picture {
    pub fn new(pictures: Rc<Pictures>, node: NodeId) -> Self {
        Self { pictures, node, source: None, trim: false, requested: None, shown: None, shown_at: None }
    }

    fn cancel(&mut self) {
        if let Some((_, cancelled)) = self.requested.take() {
            cancelled.store(true, Ordering::Relaxed);
        }
        self.pictures.ready.borrow_mut().remove(&self.node);
    }
}

impl Drop for Picture {
    fn drop(&mut self) {
        self.cancel();
    }
}

impl Widget for Picture {
    fn attribute_changed(&mut self, name: &str, _: Option<&str>, value: Option<&str>) {
        if name == "data-src" {
            self.cancel();
            self.source = value.filter(|v| !v.is_empty()).map(|v| self.pictures.root.join(v));
        } else if name == "data-trim" {
            self.trim = value.is_some();
        }
    }

    fn requires_redraw(&self) -> bool {
        self.shown_at.is_some_and(|at| at.elapsed().as_secs_f64() < FADE)
    }

    fn paint(
        &mut self,
        ctx: &mut dyn RenderContext,
        styles: &ComputedStyles,
        width: u32,
        height: u32,
        scale: f64,
    ) -> Scene {
        use style::computed_values::object_fit::T as Fit;
        let mut scene = Scene::new();
        if width == 0 || height == 0 {
            return scene;
        }
        let contain = matches!(styles.clone_object_fit(), Fit::Contain | Fit::ScaleDown);
        if let Some(path) = &self.source {
            let grown = |had: (u32, u32)| width > had.0 + had.0 / 8 || height > had.1 + had.1 / 8;
            if self.requested.as_ref().is_none_or(|(had, _)| grown(*had)) {
                let cancelled = Arc::new(AtomicBool::new(false));
                self.pictures.request(Job {
                    node: self.node,
                    path: path.clone(),
                    size: (width, height),
                    contain,
                    trim: self.trim,
                    cancelled: cancelled.clone(),
                });
                self.requested = Some(((width, height), cancelled));
            }
        }
        if let Some(image) = self.pictures.ready.borrow_mut().remove(&self.node) {
            let (w, h) = (image.width, image.height);
            if let Some((old, ..)) = self.shown.take() {
                ctx.unregister_resource(old);
            } else {
                self.shown_at = Some(Instant::now());
            }
            self.shown = ctx.try_register_custom_resource(Box::new(image)).ok().map(|id| (id, w, h));
        }
        let Some((image, w, h)) = self.shown else { return scene };
        let (width, height) = (width as f64, height as f64);
        let ratio = (width / w as f64, height / h as f64);
        let fit = if contain { ratio.0.min(ratio.1) } else { ratio.0.max(ratio.1) };
        let position = styles.slow_clone_object_position();
        let place = |space: f64, axis: &style::values::computed::LengthPercentage| {
            axis.resolve(style::values::computed::Length::new(space as f32)).px() as f64
        };
        let (free_x, free_y) = (width - w as f64 * fit, height - h as f64 * fit);
        let origin = (place(free_x, &position.horizontal), place(free_y, &position.vertical));
        let picture = Affine::translate(origin) * Affine::scale(fit);
        let alpha = self.shown_at.map_or(1.0, |at| (at.elapsed().as_secs_f64() / FADE).min(1.0));
        let sampler = ImageSampler { alpha: alpha as f32, ..Default::default() };
        let area = picture.transform_rect_bbox(Rect::new(0.0, 0.0, w as f64, h as f64));
        let area = area.intersect(Rect::new(0.0, 0.0, width, height));
        let corner = &styles.get_border().border_top_left_radius.0.width.0;
        let radius = corner.resolve(style::values::computed::Length::new((width / scale) as f32)).px() as f64 * scale;
        let filled = area.width() > width - 3.0 && area.height() > height - 3.0;
        let area = if filled { Rect::new(0.0, 0.0, width, height).to_rounded_rect(radius) } else { area.to_rounded_rect(0.0) };
        scene.fill(
            Fill::NonZero,
            Affine::IDENTITY,
            Paint::Resource(ImageBrush { image, sampler }),
            Some(picture),
            &area,
            AntiAliasing::Enabled,
        );
        scene
    }
}
