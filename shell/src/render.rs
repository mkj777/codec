use std::any::Any;
use std::cell::Cell;
use std::collections::HashMap;
use std::hash::{DefaultHasher, Hash, Hasher};
use std::mem::ManuallyDrop;
use std::sync::{Arc, Mutex};
use std::thread::JoinHandle;
use std::time::{Duration, Instant};

use anyrender::filters::{Filter, FilterEffect};
use anyrender::{
    AntiAliasing, BoxShadowGeometry, BoxShadowKind, Glyph, GlyphPixelSnap, MaskMode, NonUniformRoundedRect,
    NormalizedCoord, Paint, PaintRef, PaintScene, RegisterResourceError, RegisterResourceErrorKind, RenderContext,
    ResourceId, WindowHandle, WindowRenderer,
};
use kurbo::{Affine, Cap, Join, PathEl, Point, Rect, Shape, Stroke, Vec2};
use peniko::{Blob, BlendMode, Color, Compose, Extend, Fill, FontData, Gradient, GradientKind, ImageAlphaType, ImageBrushRef,
    ImageFormat, ImageQuality, StyleRef,};
use raw_window_handle::RawWindowHandle;
use windows::Win32::Graphics::Gdi::{DEVMODEW, ENUM_CURRENT_SETTINGS, EnumDisplaySettingsW};
use windows::core::PCWSTR;
use windows::Win32::Foundation::{D2DERR_RECREATE_TARGET, HMODULE, HWND};
use windows::Win32::Graphics::Direct2D::Common::*;
use windows::Win32::Graphics::Direct2D::*;
use windows::Win32::Graphics::Direct3D::{D3D_DRIVER_TYPE_HARDWARE, D3D_DRIVER_TYPE_WARP};
use windows::Win32::Graphics::Direct3D11::*;
use windows::Win32::Graphics::DirectWrite::*;
use windows::Win32::Graphics::Dxgi::Common::*;
use windows::Win32::Graphics::Dxgi::*;
use windows::Win32::Graphics::Gdi::{RDW_INTERNALPAINT, RedrawWindow};
use windows::Win32::System::Com::{IAgileObject, IAgileObject_Impl};
use windows::core::{Interface, Result, implement};
use windows_numerics::{Matrix3x2, Vector2};

use crate::report::report;
use crate::video::Frames;
use crate::watch::watch;

const LARGEST_SURFACE: u32 = 16384;
const MICROSOFT: u32 = 0x1414;
const TOLERANCE: f64 = 0.1;
const SHADOW_CACHE_LIMIT: usize = 96;
const IMAGE_IDLE_FRAMES: u64 = 240;

fn matrix(a: Affine) -> Matrix3x2 {
    let [m11, m12, m21, m22, m31, m32] = a.as_coeffs().map(|v| v as f32);
    Matrix3x2 { m11, m12, m21, m22, m31, m32 }
}

fn vec2(p: Point) -> Vector2 {
    Vector2 { x: p.x as f32, y: p.y as f32 }
}

fn rect_f(r: Rect) -> D2D_RECT_F {
    D2D_RECT_F { left: r.x0 as f32, top: r.y0 as f32, right: r.x1 as f32, bottom: r.y1 as f32 }
}

fn color_f(c: Color) -> D2D1_COLOR_F {
    let [r, g, b, a] = c.components;
    D2D1_COLOR_F { r, g, b, a }
}

fn axis_aligned(a: Affine) -> bool {
    let c = a.as_coeffs();
    c[1].abs() < 1e-6 && c[2].abs() < 1e-6
}

fn interpolation(quality: ImageQuality) -> D2D1_INTERPOLATION_MODE {
    match quality {
        ImageQuality::Low => D2D1_INTERPOLATION_MODE_NEAREST_NEIGHBOR,
        ImageQuality::Medium => D2D1_INTERPOLATION_MODE_LINEAR,
        ImageQuality::High => D2D1_INTERPOLATION_MODE_HIGH_QUALITY_CUBIC,
    }
}

fn extend(e: Extend) -> D2D1_EXTEND_MODE {
    match e {
        Extend::Pad => D2D1_EXTEND_MODE_CLAMP,
        Extend::Repeat => D2D1_EXTEND_MODE_WRAP,
        Extend::Reflect => D2D1_EXTEND_MODE_MIRROR,
    }
}

fn bytes_of<T>(v: &T) -> &[u8] {
    unsafe { std::slice::from_raw_parts(v as *const T as *const u8, size_of::<T>()) }
}

pub struct Gpu {
    pub d3d: ID3D11Device,
    pub factory: ID2D1Factory1,
    pub device: ID2D1Device,
    pub dwrite: IDWriteFactory6,
    font_loader: IDWriteInMemoryFontFileLoader,
    dxgi_factory: IDXGIFactory2,
    /// Windows draws with the processor, for example while a graphics driver is being installed.
    software: bool,
}

/// Lets DirectWrite read a font where it lies. Without an owner it would copy the whole file.
#[implement(IAgileObject)]
struct FontOwner {
    _data: Blob<u8>,
}

impl IAgileObject_Impl for FontOwner_Impl {}

struct Early(ID3D11Device);
unsafe impl Send for Early {}

static EARLY: Mutex<Option<JoinHandle<Result<Early>>>> = Mutex::new(None);

/// Opens the graphics device beside everything else, because the driver takes longer than the rest of the start.
pub fn prepare() {
    *EARLY.lock().unwrap() = Some(std::thread::spawn(|| open_device().map(Early)));
}

fn open_device() -> Result<ID3D11Device> {
    unsafe {
        let flags = D3D11_CREATE_DEVICE_BGRA_SUPPORT
            | D3D11_CREATE_DEVICE_SINGLETHREADED
            | D3D11_CREATE_DEVICE_PREVENT_INTERNAL_THREADING_OPTIMIZATIONS;
        let mut device = None;
        for driver in [D3D_DRIVER_TYPE_HARDWARE, D3D_DRIVER_TYPE_WARP] {
            let opened =
                D3D11CreateDevice(None, driver, HMODULE::default(), flags, None, D3D11_SDK_VERSION, Some(&mut device), None, None);
            if opened.is_ok() {
                break;
            }
        }
        device.ok_or(D2DERR_RECREATE_TARGET.into())
    }
}

impl Gpu {
    pub fn new() -> Result<Self> {
        let early = EARLY.lock().unwrap().take().and_then(|thread| thread.join().ok()?.ok());
        let d3d = early.map_or_else(open_device, |early| Ok(early.0))?;
        unsafe {
            let dxgi: IDXGIDevice1 = d3d.cast()?;
            dxgi.SetMaximumFrameLatency(1)?;
            let adapter = dxgi.GetAdapter()?;
            let software = adapter.GetDesc()?.VendorId == MICROSOFT;
            let dxgi_factory: IDXGIFactory2 = adapter.GetParent()?;
            let factory: ID2D1Factory1 = D2D1CreateFactory(D2D1_FACTORY_TYPE_SINGLE_THREADED, None)?;
            let device = factory.CreateDevice(&dxgi)?;
            device.SetMaximumTextureMemory(24 << 20);
            let dwrite: IDWriteFactory6 = DWriteCreateFactory(DWRITE_FACTORY_TYPE_SHARED)?;
            let font_loader = dwrite.CreateInMemoryFontFileLoader()?;
            dwrite.RegisterFontFileLoader(&font_loader)?;
            Ok(Self { d3d, factory, device, dwrite, font_loader, dxgi_factory, software })
        }
    }

    fn context(&self) -> Result<Ctx> {
        unsafe {
            let dc = self.device.CreateDeviceContext(D2D1_DEVICE_CONTEXT_OPTIONS_NONE)?;
            dc.SetUnitMode(D2D1_UNIT_MODE_PIXELS);
            dc.SetTextAntialiasMode(D2D1_TEXT_ANTIALIAS_MODE_GRAYSCALE);
            let brush = dc.CreateSolidColorBrush(&D2D1_COLOR_F { r: 0.0, g: 0.0, b: 0.0, a: 1.0 }, None)?;
            Ok(Ctx { dc, brush })
        }
    }

    fn path_geometry(&self, path: impl Iterator<Item = PathEl>, fill: Fill) -> Result<ID2D1PathGeometry1> {
        unsafe {
            let geometry = self.factory.CreatePathGeometry()?;
            let sink = geometry.Open()?;
            sink.SetFillMode(match fill {
                Fill::NonZero => D2D1_FILL_MODE_WINDING,
                Fill::EvenOdd => D2D1_FILL_MODE_ALTERNATE,
            });
            let mut open = false;
            for el in path {
                match el {
                    PathEl::MoveTo(p) => {
                        if open {
                            sink.EndFigure(D2D1_FIGURE_END_OPEN);
                        }
                        sink.BeginFigure(vec2(p), D2D1_FIGURE_BEGIN_FILLED);
                        open = true;
                    }
                    PathEl::LineTo(p) => sink.AddLine(vec2(p)),
                    PathEl::QuadTo(a, b) => {
                        sink.AddQuadraticBezier(&D2D1_QUADRATIC_BEZIER_SEGMENT { point1: vec2(a), point2: vec2(b) })
                    }
                    PathEl::CurveTo(a, b, c) => sink.AddBezier(&D2D1_BEZIER_SEGMENT {
                        point1: vec2(a),
                        point2: vec2(b),
                        point3: vec2(c),
                    }),
                    PathEl::ClosePath => {
                        if open {
                            sink.EndFigure(D2D1_FIGURE_END_CLOSED);
                        }
                        open = false;
                    }
                }
            }
            if open {
                sink.EndFigure(D2D1_FIGURE_END_OPEN);
            }
            sink.Close()?;
            Ok(geometry)
        }
    }

    pub fn upload(&self, dc: &ID2D1DeviceContext, width: u32, height: u32, bgra_premultiplied: &[u8]) -> Result<ID2D1Bitmap1> {
        bitmap(dc, width, height, Some(bgra_premultiplied), DXGI_FORMAT_B8G8R8A8_UNORM, D2D1_BITMAP_OPTIONS_NONE)
    }
}

fn bitmap(
    dc: &ID2D1DeviceContext,
    width: u32,
    height: u32,
    data: Option<&[u8]>,
    format: DXGI_FORMAT,
    options: D2D1_BITMAP_OPTIONS,
) -> Result<ID2D1Bitmap1> {
    let props = D2D1_BITMAP_PROPERTIES1 {
        pixelFormat: D2D1_PIXEL_FORMAT { format, alphaMode: D2D1_ALPHA_MODE_PREMULTIPLIED },
        dpiX: 96.0,
        dpiY: 96.0,
        bitmapOptions: options,
        colorContext: ManuallyDrop::new(None),
    };
    unsafe { dc.CreateBitmap(D2D_SIZE_U { width, height }, data.map(|d| d.as_ptr() as _), width * 4, &props) }
}

/// A picture that only lives on the graphics card.
#[derive(Clone)]
pub struct GpuImage {
    pub width: u32,
    pub height: u32,
    pub bgra_premultiplied: Vec<u8>,
}

struct Ctx {
    dc: ID2D1DeviceContext,
    brush: ID2D1SolidColorBrush,
}

struct Shadow {
    brush: ID2D1Brush,
    area: ID2D1GeometryRealization,
    used: u64,
}

#[derive(Default)]
struct Cache {
    frame: u64,
    images: HashMap<u64, (ID2D1Bitmap1, u64)>,
    fonts: HashMap<u64, IDWriteFontFace>,
    shadows: HashMap<u64, Shadow>,
    gradients: HashMap<u64, (ID2D1Brush, u64)>,
    contexts: Vec<Ctx>,
}

enum Geometry {
    Rect(D2D_RECT_F),
    Round(D2D1_ROUNDED_RECT),
    Path(ID2D1PathGeometry1),
}

struct Clip {
    transform: Affine,
    bounds: Rect,
    geometry: Geometry,
}

enum Layer {
    Skipped,
    Pending(Clip),
    AxisClip,
    Geometry,
    Offscreen { list: ID2D1CommandList, clip: Clip, blend: BlendMode, alpha: f32, filter: Option<Arc<Filter>> },
    Mask { list: ID2D1CommandList, mode: MaskMode, clip: Clip },
}

pub struct D2dScene<'a> {
    gpu: &'a Gpu,
    cache: &'a mut Cache,
    resources: &'a mut Resources,
    stack: Vec<Ctx>,
    layers: Vec<Layer>,
}

impl D2dScene<'_> {
    fn dc(&self) -> &ID2D1DeviceContext {
        &self.stack.last().unwrap().dc
    }

    fn set_transform(&self, a: Affine) {
        unsafe { self.dc().SetTransform(&matrix(a)) }
    }

    fn geometry(&self, shape: &impl Shape, fill: Fill) -> Result<Geometry> {
        if let Some(r) = shape.as_rect() {
            return Ok(Geometry::Rect(rect_f(r)));
        }
        if let Some(r) = shape.as_rounded_rect()
            && let Some(radius) = r.radii().as_single_radius()
        {
            return Ok(Geometry::Round(D2D1_ROUNDED_RECT {
                rect: rect_f(r.rect()),
                radiusX: radius as f32,
                radiusY: radius as f32,
            }));
        }
        Ok(Geometry::Path(self.gpu.path_geometry(shape.path_elements(TOLERANCE), fill)?))
    }

    fn clip(&self, transform: Affine, shape: &impl Shape, fill: Fill) -> Result<Clip> {
        Ok(Clip { transform, bounds: shape.bounding_box(), geometry: self.geometry(shape, fill)? })
    }

    fn as_d2d(&self, geometry: &Geometry) -> Result<ID2D1Geometry> {
        unsafe {
            Ok(match geometry {
                Geometry::Rect(r) => self.gpu.factory.CreateRectangleGeometry(r)?.into(),
                Geometry::Round(r) => self.gpu.factory.CreateRoundedRectangleGeometry(r)?.into(),
                Geometry::Path(p) => <&ID2D1Geometry>::from(p).clone(),
            })
        }
    }

    fn push_geometry_layer(&self, clip: &Clip, alpha: f32) -> Result<()> {
        self.set_transform(clip.transform);
        let geometry = match clip.geometry {
            Geometry::Rect(_) => None,
            _ => Some(self.as_d2d(&clip.geometry)?),
        };
        let mut params = D2D1_LAYER_PARAMETERS1 {
            contentBounds: rect_f(clip.bounds),
            geometricMask: ManuallyDrop::new(geometry),
            maskAntialiasMode: D2D1_ANTIALIAS_MODE_PER_PRIMITIVE,
            maskTransform: Matrix3x2::identity(),
            opacity: alpha,
            opacityBrush: ManuallyDrop::new(None),
            layerOptions: D2D1_LAYER_OPTIONS1_NONE,
        };
        unsafe {
            self.dc().PushLayer(&params, None);
            ManuallyDrop::drop(&mut params.geometricMask);
        }
        Ok(())
    }

    fn flush_pending(&mut self) {
        if !matches!(self.layers.last(), Some(Layer::Pending(_))) {
            return;
        }
        let Some(Layer::Pending(clip)) = self.layers.pop() else { return };
        self.layers.push(match self.push_geometry_layer(&clip, 1.0) {
            Ok(()) => Layer::Geometry,
            Err(_) => Layer::Skipped,
        });
    }

    fn push_context(&mut self) -> Result<ID2D1CommandList> {
        let ctx = match self.cache.contexts.pop() {
            Some(ctx) => ctx,
            None => self.gpu.context()?,
        };
        unsafe {
            let list = ctx.dc.CreateCommandList()?;
            ctx.dc.SetTarget(&list);
            ctx.dc.BeginDraw();
            self.stack.push(ctx);
            Ok(list)
        }
    }

    fn pop_context(&mut self, list: &ID2D1CommandList) -> Result<()> {
        let ctx = self.stack.pop().unwrap();
        unsafe {
            let ended = ctx.dc.EndDraw(None, None);
            ctx.dc.SetTarget(None);
            self.cache.contexts.push(ctx);
            ended?;
            list.Close()
        }
    }

    fn effect(&self, id: &windows::core::GUID, input: &ID2D1Image) -> Result<ID2D1Effect> {
        unsafe {
            let effect = self.dc().CreateEffect(id)?;
            effect.SetInput(0, input, true);
            Ok(effect)
        }
    }

    fn blur(&self, input: &ID2D1Image, std_dev: f32) -> Result<ID2D1Image> {
        unsafe {
            let effect = self.effect(&CLSID_D2D1GaussianBlur, input)?;
            effect.SetValue(
                D2D1_GAUSSIANBLUR_PROP_STANDARD_DEVIATION.0 as u32,
                D2D1_PROPERTY_TYPE_FLOAT,
                bytes_of(&std_dev),
            )?;
            effect.GetOutput()
        }
    }

    fn filtered(&self, mut image: ID2D1Image, filter: &Filter) -> Result<ID2D1Image> {
        for node in filter.nodes() {
            image = match &node.effect {
                FilterEffect::GaussianBlur(b) => self.blur(&image, b.std_deviation_x)?,
                FilterEffect::ColorMatrix(m) => unsafe {
                    // The graph stores rows of (r, g, b, a, offset); Direct2D wants them as columns.
                    let source: &[f32; 20] = &m.0;
                    let mut target = [0f32; 20];
                    for row in 0..4 {
                        for column in 0..5 {
                            target[column * 4 + row] = source[row * 5 + column];
                        }
                    }
                    let effect = self.effect(&CLSID_D2D1ColorMatrix, &image)?;
                    effect.SetValue(
                        D2D1_COLORMATRIX_PROP_COLOR_MATRIX.0 as u32,
                        D2D1_PROPERTY_TYPE_MATRIX_5X4,
                        bytes_of(&target),
                    )?;
                    effect.GetOutput()?
                },
                _ => image,
            };
        }
        Ok(image)
    }

    fn draw_layer(&mut self, image: &ID2D1Image, clip: &Clip, blend: BlendMode, alpha: f32) -> Result<()> {
        self.push_geometry_layer(clip, alpha)?;
        self.set_transform(Affine::IDENTITY);
        let mode = match blend.compose {
            Compose::PlusLighter | Compose::Plus => D2D1_COMPOSITE_MODE_PLUS,
            Compose::DestIn => D2D1_COMPOSITE_MODE_DESTINATION_IN,
            Compose::DestOut => D2D1_COMPOSITE_MODE_DESTINATION_OUT,
            Compose::SrcIn => D2D1_COMPOSITE_MODE_SOURCE_IN,
            Compose::SrcAtop => D2D1_COMPOSITE_MODE_SOURCE_ATOP,
            Compose::Xor => D2D1_COMPOSITE_MODE_XOR,
            _ => D2D1_COMPOSITE_MODE_SOURCE_OVER,
        };
        unsafe {
            self.dc().DrawImage(image, None, None, D2D1_INTERPOLATION_MODE_LINEAR, mode);
            self.dc().PopLayer();
        }
        Ok(())
    }

    fn image_bitmap(&mut self, image: ImageBrushRef<'_>) -> Option<ID2D1Bitmap1> {
        let data = image.image;
        let id = data.data.id();
        let frame = self.cache.frame;
        if let Some((bitmap, used)) = self.cache.images.get_mut(&id) {
            *used = frame;
            return Some(bitmap.clone());
        }
        let format = match data.format {
            ImageFormat::Rgba8 => DXGI_FORMAT_R8G8B8A8_UNORM,
            _ => DXGI_FORMAT_B8G8R8A8_UNORM,
        };
        let source = data.data.data();
        let opaque = source.chunks_exact(4).all(|p| p[3] == 255);
        let created = if data.alpha_type == ImageAlphaType::AlphaPremultiplied || opaque {
            bitmap(self.dc(), data.width, data.height, Some(source), format, D2D1_BITMAP_OPTIONS_NONE)
        } else {
            let mut pixels = source.to_vec();
            for p in pixels.chunks_exact_mut(4) {
                let a = p[3] as u32;
                for c in &mut p[..3] {
                    *c = ((*c as u32 * a + 127) / 255) as u8;
                }
            }
            bitmap(self.dc(), data.width, data.height, Some(&pixels), format, D2D1_BITMAP_OPTIONS_NONE)
        }
        .ok()?;
        self.cache.images.insert(id, (created.clone(), frame));
        Some(created)
    }

    fn cached_gradient(&mut self, gradient: &Gradient, transform: Affine) -> Result<ID2D1Brush> {
        let mut hasher = DefaultHasher::new();
        for stop in gradient.stops.iter() {
            stop.offset.to_bits().hash(&mut hasher);
            stop.color.to_alpha_color::<peniko::color::Srgb>().components.map(f32::to_bits).hash(&mut hasher);
        }
        let points = match &gradient.kind {
            GradientKind::Linear(l) => [l.start.x, l.start.y, l.end.x, l.end.y, 0.0],
            GradientKind::Radial(r) => [r.start_center.x, r.start_center.y, r.end_center.x, r.end_center.y, r.end_radius as f64],
            GradientKind::Sweep(s) => [s.center.x, s.center.y, s.start_angle as f64, s.end_angle as f64, 1.0],
        };
        points.map(f64::to_bits).hash(&mut hasher);
        (std::mem::discriminant(&gradient.kind), extend(gradient.extend).0).hash(&mut hasher);
        let key = hasher.finish();
        let frame = self.cache.frame;
        if let Some((brush, used)) = self.cache.gradients.get_mut(&key) {
            *used = frame;
            unsafe { brush.SetTransform(&matrix(transform)) };
            return Ok(brush.clone());
        }
        let brush = self.gradient(gradient, transform)?;
        self.cache.gradients.insert(key, (brush.clone(), frame));
        Ok(brush)
    }

    fn gradient(&self, gradient: &Gradient, transform: Affine) -> Result<ID2D1Brush> {
        let stops: Vec<D2D1_GRADIENT_STOP> = gradient
            .stops
            .iter()
            .map(|s| D2D1_GRADIENT_STOP { position: s.offset, color: color_f(s.color.to_alpha_color()) })
            .collect();
        unsafe {
            let collection = self.dc().CreateGradientStopCollection(
                &stops,
                D2D1_COLOR_SPACE_SRGB,
                D2D1_COLOR_SPACE_SRGB,
                D2D1_BUFFER_PRECISION_16BPC_FLOAT,
                extend(gradient.extend),
                D2D1_COLOR_INTERPOLATION_MODE_PREMULTIPLIED,
            )?;
            let props = D2D1_BRUSH_PROPERTIES { opacity: 1.0, transform: matrix(transform) };
            Ok(match &gradient.kind {
                GradientKind::Radial(r) => self
                    .dc()
                    .CreateRadialGradientBrush(
                        &D2D1_RADIAL_GRADIENT_BRUSH_PROPERTIES {
                            center: vec2(r.end_center),
                            gradientOriginOffset: vec2((r.start_center - r.end_center).to_point()),
                            radiusX: r.end_radius,
                            radiusY: r.end_radius,
                        },
                        Some(&props),
                        &collection,
                    )?
                    .into(),
                GradientKind::Linear(l) => self
                    .dc()
                    .CreateLinearGradientBrush(
                        &D2D1_LINEAR_GRADIENT_BRUSH_PROPERTIES { startPoint: vec2(l.start), endPoint: vec2(l.end) },
                        Some(&props),
                        &collection,
                    )?
                    .into(),
                GradientKind::Sweep(s) => self
                    .dc()
                    .CreateLinearGradientBrush(
                        &D2D1_LINEAR_GRADIENT_BRUSH_PROPERTIES { startPoint: vec2(s.center), endPoint: vec2(s.center) },
                        Some(&props),
                        &collection,
                    )?
                    .into(),
            })
        }
    }

    fn bitmap_brush(
        &self,
        bitmap: &ID2D1Bitmap1,
        sampler: &peniko::ImageSampler,
        transform: Affine,
    ) -> Result<ID2D1Brush> {
        let props = D2D1_BITMAP_BRUSH_PROPERTIES1 {
            extendModeX: extend(sampler.x_extend),
            extendModeY: extend(sampler.y_extend),
            interpolationMode: interpolation(sampler.quality),
        };
        let brush = D2D1_BRUSH_PROPERTIES { opacity: sampler.alpha, transform: matrix(transform) };
        unsafe { Ok(self.dc().CreateBitmapBrush(bitmap, Some(&props), Some(&brush))?.into()) }
    }

    fn brush(&mut self, paint: PaintRef<'_>, transform: Affine) -> Option<ID2D1Brush> {
        match paint {
            Paint::Solid(color) => {
                let ctx = self.stack.last().unwrap();
                unsafe { ctx.brush.SetColor(&color_f(color)) };
                Some(<&ID2D1Brush>::from(&ctx.brush).clone())
            }
            Paint::Gradient(g) => self.cached_gradient(g, transform).ok(),
            Paint::Image(image) => {
                let sampler = image.sampler;
                let bitmap = self.image_bitmap(image)?;
                self.bitmap_brush(&bitmap, &sampler, transform).ok()
            }
            Paint::Resource(image) => {
                let brush = self.resources.brush(self.gpu, &self.stack.last().unwrap().dc, image.image)?;
                let sampler = &image.sampler;
                unsafe {
                    brush.SetExtendModeX(extend(sampler.x_extend));
                    brush.SetExtendModeY(extend(sampler.y_extend));
                    brush.SetInterpolationMode1(interpolation(sampler.quality));
                    brush.SetOpacity(sampler.alpha);
                    brush.SetTransform(&matrix(transform));
                }
                brush.cast().ok()
            }
            _ => None,
        }
    }

    fn fill_geometry(&self, geometry: &Geometry, brush: &ID2D1Brush) {
        unsafe {
            match geometry {
                Geometry::Rect(r) => self.dc().FillRectangle(r, brush),
                Geometry::Round(r) => self.dc().FillRoundedRectangle(r, brush),
                Geometry::Path(p) => self.dc().FillGeometry(p, brush, None),
            }
        }
    }

    fn font_face(&mut self, font: &FontData, coords: &[NormalizedCoord], bold: bool) -> Option<IDWriteFontFace> {
        let mut hasher = DefaultHasher::new();
        (font.data.id(), font.index, coords, bold).hash(&mut hasher);
        let key = hasher.finish();
        if let Some(face) = self.cache.fonts.get(&key) {
            return Some(face.clone());
        }
        let data = font.data.data();
        let simulations = if bold { DWRITE_FONT_SIMULATIONS_BOLD } else { DWRITE_FONT_SIMULATIONS_NONE };
        let owner: IAgileObject = FontOwner { _data: font.data.clone() }.into();
        let face = unsafe {
            let factory = &self.gpu.dwrite;
            let file = self
                .gpu
                .font_loader
                .CreateInMemoryFontFileReference(factory, data.as_ptr() as _, data.len() as u32, &owner)
                .ok()?;
            let resource = factory.CreateFontResource(&file, font.index).ok()?;
            let count = resource.GetFontAxisCount() as usize;
            let mut values = vec![DWRITE_FONT_AXIS_VALUE::default(); count];
            let mut ranges = vec![DWRITE_FONT_AXIS_RANGE::default(); count];
            resource.GetDefaultFontAxisValues(&mut values).ok()?;
            resource.GetFontAxisRanges(&mut ranges).ok()?;
            for (i, coord) in coords.iter().enumerate().take(count) {
                let n = *coord as f32 / 16384.0;
                let default = values[i].value;
                values[i].value += if n < 0.0 {
                    n * (default - ranges[i].minValue)
                } else {
                    n * (ranges[i].maxValue - default)
                };
            }
            let face: IDWriteFontFace = resource.CreateFontFace(simulations, &values).ok()?.into();
            face
        };
        self.cache.fonts.insert(key, face.clone());
        Some(face)
    }

    /// The blurred shadow as a brush, and the area it may cover. Blurring and tessellating are the slow parts,
    /// and boxes of the same size share both.
    fn shadow(&mut self, geometry: &BoxShadowGeometry, color: Color) -> Result<(ID2D1Brush, ID2D1GeometryRealization)> {
        let shadow = geometry.shadow.rect;
        let caster = geometry.box_shape.rect;
        let quantize = |v: f64| (v * 4.0).round() as i64;
        let mut hasher = DefaultHasher::new();
        for rect in [shadow, caster] {
            [rect.x0, rect.y0, rect.x1, rect.y1].map(quantize).hash(&mut hasher);
        }
        for radii in [geometry.shadow.radii, geometry.box_shape.radii] {
            for r in [radii.top_left, radii.top_right, radii.bottom_right, radii.bottom_left] {
                (quantize(r.x), quantize(r.y)).hash(&mut hasher);
            }
        }
        let [r, g, b, _] = color.to_rgba8().to_u8_array();
        (quantize(geometry.std_dev), r, g, b, std::mem::discriminant(&geometry.kind)).hash(&mut hasher);
        let key = hasher.finish();
        let frame = self.cache.frame;
        if let Some(found) = self.cache.shadows.get_mut(&key) {
            found.used = frame;
            return Ok((found.brush.clone(), found.area.clone()));
        }

        let margin = geometry.std_dev * 3.0;
        let extent = if geometry.is_inset() {
            caster.union(shadow).inflate(margin, margin)
        } else {
            shadow.inflate(margin, margin)
        };
        let resolution = (3.0 / geometry.std_dev).min(1.0);
        let width = (extent.width() * resolution).ceil().clamp(1.0, 4096.0) as u32;
        let height = (extent.height() * resolution).ceil().clamp(1.0, 4096.0) as u32;
        let opaque = Color::from_rgb8(r, g, b);

        let list = self.push_context()?;
        let into = Affine::scale(resolution) * Affine::translate(-extent.origin().to_vec2());
        let path = geometry.unblurred_path();
        self.fill(Fill::NonZero, into, opaque, None, &path, AntiAliasing::Enabled);
        self.pop_context(&list)?;
        let ctx = match self.cache.contexts.pop() {
            Some(ctx) => ctx,
            None => self.gpu.context()?,
        };
        let target = bitmap(&ctx.dc, width, height, None, DXGI_FORMAT_B8G8R8A8_UNORM, D2D1_BITMAP_OPTIONS_TARGET)?;
        self.stack.push(ctx);
        let blurred = self.blur((&list).into(), (geometry.std_dev * resolution) as f32);
        let ctx = self.stack.pop().unwrap();
        unsafe {
            ctx.dc.SetTarget(&target);
            ctx.dc.BeginDraw();
            ctx.dc.SetTransform(&Matrix3x2::identity());
            ctx.dc.Clear(None);
            if let Ok(image) = &blurred {
                ctx.dc.DrawImage(image, None, None, D2D1_INTERPOLATION_MODE_LINEAR, D2D1_COMPOSITE_MODE_SOURCE_OVER);
            }
            ctx.dc.EndDraw(None, None)?;
            ctx.dc.SetTarget(None);
        }
        self.cache.contexts.push(ctx);

        let place = Affine::translate(extent.origin().to_vec2()) * Affine::scale(1.0 / resolution);
        let brush = self.bitmap_brush(&target, &peniko::ImageSampler::default(), place)?;
        let area = if geometry.kind == BoxShadowKind::OutsetUnclipped {
            geometry.area.bounding_box().to_path(TOLERANCE)
        } else {
            geometry.area.clone()
        };
        let area = self.gpu.path_geometry(area.iter(), Fill::NonZero)?;
        let area = unsafe {
            self.dc().cast::<ID2D1DeviceContext1>()?.CreateFilledGeometryRealization(&area, TOLERANCE as f32)?
        };
        self.cache.shadows.insert(key, Shadow { brush: brush.clone(), area: area.clone(), used: frame });
        Ok((brush, area))
    }

    fn stroke_style(&self, stroke: &Stroke) -> Option<ID2D1StrokeStyle1> {
        let cap = |c: Cap| match c {
            Cap::Butt => D2D1_CAP_STYLE_FLAT,
            Cap::Square => D2D1_CAP_STYLE_SQUARE,
            Cap::Round => D2D1_CAP_STYLE_ROUND,
        };
        let props = D2D1_STROKE_STYLE_PROPERTIES1 {
            startCap: cap(stroke.start_cap),
            endCap: cap(stroke.end_cap),
            dashCap: cap(stroke.start_cap),
            lineJoin: match stroke.join {
                Join::Bevel => D2D1_LINE_JOIN_BEVEL,
                Join::Miter => D2D1_LINE_JOIN_MITER_OR_BEVEL,
                Join::Round => D2D1_LINE_JOIN_ROUND,
            },
            miterLimit: stroke.miter_limit as f32,
            dashStyle: if stroke.dash_pattern.is_empty() { D2D1_DASH_STYLE_SOLID } else { D2D1_DASH_STYLE_CUSTOM },
            dashOffset: (stroke.dash_offset / stroke.width.max(1e-6)) as f32,
            transformType: D2D1_STROKE_TRANSFORM_TYPE_NORMAL,
        };
        let dashes: Vec<f32> =
            stroke.dash_pattern.iter().map(|d| (d / stroke.width.max(1e-6)) as f32).collect();
        unsafe {
            self.gpu.factory.CreateStrokeStyle(&props, (!dashes.is_empty()).then_some(&dashes[..])).ok()
        }
    }
}

impl RenderContext for D2dScene<'_> {
    fn try_register_custom_resource(
        &mut self,
        resource: Box<dyn Any>,
    ) -> std::result::Result<ResourceId, RegisterResourceError> {
        self.resources.register(resource)
    }

    fn unregister_resource(&mut self, id: ResourceId) {
        self.resources.entries.remove(&id);
    }
}

impl PaintScene for D2dScene<'_> {
    fn reset(&mut self) {}

    fn push_layer(
        &mut self,
        fill: Fill,
        blend: impl Into<BlendMode>,
        alpha: f32,
        transform: Affine,
        clip: &impl Shape,
        filter: Option<Arc<Filter>>,
        _backdrop_filter: Option<Arc<Filter>>,
    ) {
        self.flush_pending();
        let blend = blend.into();
        let Ok(clip) = self.clip(transform, clip, fill) else {
            self.layers.push(Layer::Skipped);
            return;
        };
        let isolated = alpha >= 1.0 - f32::EPSILON && alpha < 1.0;
        if filter.is_none() && !isolated && blend == BlendMode::default() {
            let pushed = self.push_geometry_layer(&clip, alpha).is_ok();
            self.layers.push(if pushed { Layer::Geometry } else { Layer::Skipped });
            return;
        }
        match self.push_context() {
            Ok(list) => self.layers.push(Layer::Offscreen { list, clip, blend, alpha, filter }),
            Err(_) => self.layers.push(Layer::Skipped),
        }
    }

    fn push_clip_layer(&mut self, fill: Fill, transform: Affine, clip: &impl Shape) {
        self.flush_pending();
        if let Some(rect) = clip.as_rect()
            && axis_aligned(transform)
        {
            self.set_transform(transform);
            unsafe { self.dc().PushAxisAlignedClip(&rect_f(rect), D2D1_ANTIALIAS_MODE_PER_PRIMITIVE) };
            self.layers.push(Layer::AxisClip);
            return;
        }
        let layer = self.clip(transform, clip, fill).map(Layer::Pending).unwrap_or(Layer::Skipped);
        self.layers.push(layer);
    }

    fn push_mask_layer(&mut self, fill: Fill, mode: MaskMode, transform: Affine, clip: &impl Shape) {
        self.flush_pending();
        let layer = self
            .clip(transform, clip, fill)
            .and_then(|clip| Ok(Layer::Mask { list: self.push_context()?, mode, clip }))
            .unwrap_or(Layer::Skipped);
        self.layers.push(layer);
    }

    fn pop_layer(&mut self) {
        match self.layers.pop() {
            Some(Layer::AxisClip) => unsafe { self.dc().PopAxisAlignedClip() },
            Some(Layer::Geometry) => unsafe { self.dc().PopLayer() },
            Some(Layer::Offscreen { list, clip, blend, alpha, filter }) => {
                let _ = self.pop_context(&list).and_then(|()| {
                    let image = <&ID2D1Image>::from(&list).clone();
                    let image = match &filter {
                        Some(filter) => self.filtered(image, filter)?,
                        None => image,
                    };
                    self.draw_layer(&image, &clip, blend, alpha)
                });
            }
            Some(Layer::Mask { list, mode, clip }) => {
                let _ = self.pop_context(&list).and_then(|()| self.apply_mask(&list, mode, &clip));
            }
            _ => {}
        }
    }

    fn stroke<'a>(
        &mut self,
        style: &Stroke,
        transform: Affine,
        brush: impl Into<PaintRef<'a>>,
        brush_transform: Option<Affine>,
        shape: &impl Shape,
        _anti_aliasing: AntiAliasing,
    ) {
        self.flush_pending();
        let Some(brush) = self.brush(brush.into(), brush_transform.unwrap_or_default()) else { return };
        let Ok(geometry) = self.gpu.path_geometry(shape.path_elements(TOLERANCE), Fill::NonZero) else { return };
        self.set_transform(transform);
        let stroke_style = self.stroke_style(style);
        unsafe { self.dc().DrawGeometry(&geometry, &brush, style.width as f32, stroke_style.as_ref().map(<&ID2D1StrokeStyle>::from)) };
    }

    fn fill<'a>(
        &mut self,
        style: Fill,
        transform: Affine,
        brush: impl Into<PaintRef<'a>>,
        brush_transform: Option<Affine>,
        shape: &impl Shape,
        _anti_aliasing: AntiAliasing,
    ) {
        let brush = brush.into();
        let brush_transform = brush_transform.unwrap_or_default();
        // A rounded clip around one covering rectangle (a cover picture) becomes a single fill.
        if let (Some(Layer::Pending(clip)), Some(rect)) = (self.layers.last(), shape.as_rect())
            && axis_aligned(transform)
            && axis_aligned(clip.transform)
        {
            let covered = clip.transform.transform_rect_bbox(clip.bounds);
            let covering = transform.transform_rect_bbox(rect).inflate(0.51, 0.51);
            if covering.contains_rect(covered) {
                let Some(Layer::Pending(clip)) = self.layers.pop() else { return };
                let inner = clip.transform.inverse() * transform * brush_transform;
                if let Some(brush) = self.brush(brush, inner) {
                    self.set_transform(clip.transform);
                    self.fill_geometry(&clip.geometry, &brush);
                }
                self.layers.push(Layer::Pending(clip));
                return;
            }
        }
        self.flush_pending();
        let Ok(geometry) = self.geometry(shape, style) else { return };
        let Some(brush) = self.brush(brush, brush_transform) else { return };
        self.set_transform(transform);
        self.fill_geometry(&geometry, &brush);
    }

    fn draw_glyphs<'a, 's: 'a>(
        &'s mut self,
        font: &'a FontData,
        font_size: f32,
        _pixel_snap: GlyphPixelSnap,
        normalized_coords: &'a [NormalizedCoord],
        embolden: Vec2,
        _style: impl Into<StyleRef<'a>>,
        brush: impl Into<PaintRef<'a>>,
        brush_alpha: f32,
        transform: Affine,
        glyph_transform: Option<Affine>,
        glyphs: impl Iterator<Item = Glyph> + Clone,
        _anti_aliasing: AntiAliasing,
    ) {
        self.flush_pending();
        let Some(face) = self.font_face(font, normalized_coords, embolden != Vec2::ZERO) else { return };
        let Some(brush) = self.brush(brush.into(), Affine::IDENTITY) else { return };
        unsafe { brush.SetOpacity(brush_alpha) };
        let mut indices = Vec::with_capacity(64);
        let mut offsets = Vec::with_capacity(64);
        for glyph in glyphs {
            indices.push(glyph.id as u16);
            offsets.push(DWRITE_GLYPH_OFFSET { advanceOffset: glyph.x, ascenderOffset: -glyph.y });
        }
        let advances = vec![0f32; indices.len()];
        self.set_transform(transform * glyph_transform.unwrap_or_default());
        let mut run = DWRITE_GLYPH_RUN {
            fontFace: ManuallyDrop::new(Some(face)),
            fontEmSize: font_size,
            glyphCount: indices.len() as u32,
            glyphIndices: indices.as_ptr(),
            glyphAdvances: advances.as_ptr(),
            glyphOffsets: offsets.as_ptr(),
            isSideways: false.into(),
            bidiLevel: 0,
        };
        unsafe {
            self.dc().DrawGlyphRun(Vector2 { x: 0.0, y: 0.0 }, &run, None, &brush, DWRITE_MEASURING_MODE_NATURAL);
            brush.SetOpacity(1.0);
            ManuallyDrop::drop(&mut run.fontFace);
        }
    }

    fn draw_box_shadow(
        &mut self,
        transform: Affine,
        box_shape: &NonUniformRoundedRect,
        offset: Vec2,
        spread: f64,
        std_dev: f64,
        color: Color,
        kind: BoxShadowKind,
    ) {
        let geometry = BoxShadowGeometry::new(box_shape, offset, spread, std_dev, kind);
        if std_dev < 0.05 {
            geometry.draw_unblurred(self, transform, color);
            return;
        }
        self.flush_pending();
        let Ok((brush, area)) = self.shadow(&geometry, color) else { return };
        self.set_transform(transform);
        unsafe {
            brush.SetOpacity(color.components[3]);
            if let Ok(dc) = self.dc().cast::<ID2D1DeviceContext1>() {
                dc.DrawGeometryRealization(&area, &brush);
            }
        }
    }
}

impl D2dScene<'_> {
    fn apply_mask(&mut self, mask: &ID2D1CommandList, mode: MaskMode, clip: &Clip) -> Result<()> {
        let Some(Layer::Offscreen { list, .. }) = self.layers.last() else { return Ok(()) };
        let content = list.clone();
        self.pop_context(&content)?;
        let combined = self.push_context()?;
        unsafe {
            let mask: ID2D1Image = match mode {
                MaskMode::Alpha => <&ID2D1Image>::from(mask).clone(),
                MaskMode::Luminance => self.effect(&CLSID_D2D1LuminanceToAlpha, mask.into())?.GetOutput()?,
            };
            let effect = self.effect(&CLSID_D2D1AlphaMask, (&content).into())?;
            effect.SetInput(1, &mask, true);
            self.push_geometry_layer(clip, 1.0)?;
            self.set_transform(Affine::IDENTITY);
            self.dc().DrawImage(
                &effect.GetOutput()?,
                None,
                None,
                D2D1_INTERPOLATION_MODE_LINEAR,
                D2D1_COMPOSITE_MODE_SOURCE_OVER,
            );
            self.dc().PopLayer();
        }
        if let Some(Layer::Offscreen { list, .. }) = self.layers.last_mut() {
            *list = combined;
        }
        Ok(())
    }
}

enum Resource {
    Waiting(GpuImage),
    Ready(ID2D1BitmapBrush1),
    Video(Box<Frames>),
}

#[derive(Default)]
struct Resources {
    entries: HashMap<ResourceId, Resource>,
}

impl Resources {
    /// Lets go of everything that lay on a graphics device that is gone.
    fn lose(&mut self) {
        self.entries.retain(|_, entry| match entry {
            Resource::Video(frames) => {
                frames.lose();
                true
            }
            _ => false,
        });
    }

    fn register(&mut self, resource: Box<dyn Any>) -> std::result::Result<ResourceId, RegisterResourceError> {
        let resource = match resource.downcast::<GpuImage>() {
            Ok(image) => Resource::Waiting(*image),
            Err(other) => other.downcast::<Frames>().map(Resource::Video).map_err(|_| {
                RegisterResourceError::from(RegisterResourceErrorKind::UnsupportedResourceKind)
            })?,
        };
        let id = ResourceId::new();
        self.entries.insert(id, resource);
        Ok(id)
    }

    fn brush(&mut self, gpu: &Gpu, dc: &ID2D1DeviceContext, id: ResourceId) -> Option<ID2D1BitmapBrush1> {
        let entry = self.entries.get_mut(&id)?;
        if let Resource::Waiting(image) = entry {
            let bitmap = gpu.upload(dc, image.width, image.height, &image.bgra_premultiplied).ok()?;
            *entry = Resource::Ready(unsafe { dc.CreateBitmapBrush(&bitmap, None, None) }.ok()?);
        }
        match entry {
            Resource::Ready(brush) => Some(brush.clone()),
            Resource::Video(frames) => frames.brush(gpu, dc),
            Resource::Waiting(_) => None,
        }
    }
}

/// Waits for the refresh of the display the window is on.
///
/// `Present` would do that too, but not when vertical sync is switched off in the graphics driver.
#[derive(Default)]
struct Beat {
    output: Option<(IDXGIOutput, Instant)>,
    period: Duration,
    last: Option<Instant>,
}

impl Beat {
    fn wait(&mut self, swap_chain: &IDXGISwapChain1) {
        if self.output.as_ref().is_none_or(|(_, since)| since.elapsed() > Duration::from_millis(500)) {
            self.output = unsafe { swap_chain.GetContainingOutput() }.ok().map(|output| (output, Instant::now()));
            self.period = Duration::from_secs(1) / self.output.as_ref().and_then(|(output, _)| refresh_rate(output)).unwrap_or(60);
        }
        let waited = self.output.as_ref().is_some_and(|(output, _)| unsafe { output.WaitForVBlank() }.is_ok());
        if !waited {
            self.output = None;
        }
        // A display that is switched off does not wait but answers at once.
        let passed = self.last.map_or(self.period, |last| last.elapsed());
        if !waited || passed < self.period / 2 {
            std::thread::sleep(self.period.saturating_sub(passed));
        }
        self.last = Some(Instant::now());
    }
}

fn refresh_rate(output: &IDXGIOutput) -> Option<u32> {
    let mut mode = DEVMODEW { dmSize: size_of::<DEVMODEW>() as u16, ..Default::default() };
    let name = unsafe { output.GetDesc() }.ok()?.DeviceName;
    let known = unsafe { EnumDisplaySettingsW(PCWSTR(name.as_ptr()), ENUM_CURRENT_SETTINGS, &mut mode) };
    (known.as_bool() && mode.dmDisplayFrequency >= 24).then_some(mode.dmDisplayFrequency)
}

struct Active {
    beat: Beat,
    gpu: Gpu,
    swap_chain: IDXGISwapChain1,
    context: Option<Ctx>,
    size: (u32, u32),
    cache: Cache,
}

impl Active {
    fn new(hwnd: HWND, width: u32, height: u32) -> Result<Self> {
        let gpu = Gpu::new()?;
        let desc = DXGI_SWAP_CHAIN_DESC1 {
            Width: width.max(1),
            Height: height.max(1),
            Format: DXGI_FORMAT_B8G8R8A8_UNORM,
            SampleDesc: DXGI_SAMPLE_DESC { Count: 1, Quality: 0 },
            BufferUsage: DXGI_USAGE_RENDER_TARGET_OUTPUT,
            BufferCount: 2,
            Scaling: DXGI_SCALING_NONE,
            SwapEffect: DXGI_SWAP_EFFECT_FLIP_DISCARD,
            AlphaMode: DXGI_ALPHA_MODE_IGNORE,
            ..Default::default()
        };
        let swap_chain = unsafe { gpu.dxgi_factory.CreateSwapChainForHwnd(&gpu.d3d, hwnd, &desc, None, None)? };
        let context = gpu.context()?;
        let mut active =
            Self { beat: Beat::default(), gpu, swap_chain, context: Some(context), size: (width.max(1), height.max(1)), cache: Cache::default() };
        active.bind_target()?;
        Ok(active)
    }

    fn bind_target(&mut self) -> Result<()> {
        unsafe {
            let surface: IDXGISurface = self.swap_chain.GetBuffer(0)?;
            let props = D2D1_BITMAP_PROPERTIES1 {
                pixelFormat: D2D1_PIXEL_FORMAT {
                    format: DXGI_FORMAT_B8G8R8A8_UNORM,
                    alphaMode: D2D1_ALPHA_MODE_IGNORE,
                },
                dpiX: 96.0,
                dpiY: 96.0,
                bitmapOptions: D2D1_BITMAP_OPTIONS_TARGET | D2D1_BITMAP_OPTIONS_CANNOT_DRAW,
                colorContext: ManuallyDrop::new(None),
            };
            let dc = &self.context.as_ref().unwrap().dc;
            let target = dc.CreateBitmapFromDxgiSurface(&surface, Some(&props))?;
            dc.SetTarget(&target);
            Ok(())
        }
    }

    fn resize(&mut self, width: u32, height: u32) -> Result<()> {
        let size = (width.clamp(1, LARGEST_SURFACE), height.clamp(1, LARGEST_SURFACE));
        if size == self.size {
            return Ok(());
        }
        unsafe {
            self.context.as_ref().unwrap().dc.SetTarget(None);
            let resized =
                self.swap_chain.ResizeBuffers(0, size.0, size.1, DXGI_FORMAT_UNKNOWN, DXGI_SWAP_CHAIN_FLAG(0));
            self.bind_target()?;
            resized?;
        }
        self.size = size;
        Ok(())
    }
}

thread_local! {
    /// When the last frame began to be painted, was painted and was handed over, before waiting for the display.
    pub static DRAWN: Cell<[Instant; 3]> = Cell::new([Instant::now(); 3]);
    static DEVICES: Cell<u32> = const { Cell::new(0) };
}

/// Counts the graphics devices so far. What was given to an earlier one has to be given again.
pub fn device() -> u32 {
    DEVICES.get()
}

fn is_lost(result: &Result<()>) -> bool {
    let lost = [
        D2DERR_RECREATE_TARGET,
        DXGI_ERROR_DEVICE_HUNG,
        DXGI_ERROR_DEVICE_REMOVED,
        DXGI_ERROR_DEVICE_RESET,
        DXGI_ERROR_DRIVER_INTERNAL_ERROR,
    ];
    result.as_ref().is_err_and(|error| lost.contains(&error.code()))
}

pub struct D2dWindowRenderer {
    window: Option<HWND>,
    size: (u32, u32),
    active: Option<Active>,
    resources: Resources,
    background: Color,
}

impl D2dWindowRenderer {
    pub fn new(background: Color) -> Self {
        Self { window: None, size: (1, 1), active: None, resources: Resources::default(), background }
    }

    fn open(&mut self) {
        let Some(window) = self.window else { return };
        match watch("opening the graphics card", || Active::new(window, self.size.0, self.size.1)) {
            Ok(active) => self.active = Some(active),
            Err(error) => {
                report("display", error);
                std::thread::sleep(Duration::from_millis(250));
                self.ask_again();
            }
        }
    }

    /// Lets go of the device after the graphics driver was updated or has crashed. The next frame opens a new one.
    fn close(&mut self) {
        let Some(active) = self.active.take() else { return };
        let device = active.gpu.d3d.clone();
        drop(active);
        self.resources.lose();
        DEVICES.set(DEVICES.get() + 1);
        unsafe {
            if let Ok(context) = device.GetImmediateContext() {
                context.ClearState();
                context.Flush();
            }
        }
        self.ask_again();
    }

    fn ask_again(&self) {
        let _ = unsafe { RedrawWindow(self.window, None, None, RDW_INTERNALPAINT) };
    }

    /// Gives back what the graphics card and the driver hold for frames that nobody sees.
    pub fn trim(&mut self) {
        let Some(active) = &mut self.active else { return };
        active.cache.images.clear();
        active.cache.gradients.clear();
        active.cache.shadows.clear();
        active.cache.contexts.clear();
        unsafe {
            active.gpu.device.ClearResources(0);
            if let Ok(dxgi) = active.gpu.d3d.cast::<IDXGIDevice3>() {
                dxgi.Trim();
            }
        }
    }
}

impl RenderContext for D2dWindowRenderer {
    fn try_register_custom_resource(
        &mut self,
        resource: Box<dyn Any>,
    ) -> std::result::Result<ResourceId, RegisterResourceError> {
        self.resources.register(resource)
    }

    fn unregister_resource(&mut self, id: ResourceId) {
        self.resources.entries.remove(&id);
    }
}

impl WindowRenderer for D2dWindowRenderer {
    type ScenePainter<'a> = D2dScene<'a>;

    fn resume<F: FnOnce() + 'static>(&mut self, window: Arc<dyn WindowHandle>, width: u32, height: u32, on_ready: F) {
        let handle = window.window_handle().map(|h| h.as_raw());
        if let Ok(RawWindowHandle::Win32(handle)) = handle {
            self.window = Some(HWND(handle.hwnd.get() as _));
            self.size = (width, height);
        }
        on_ready();
    }

    fn complete_resume(&mut self) -> bool {
        self.window.is_some()
    }

    fn suspend(&mut self) {
        self.window = None;
        self.active = None;
    }

    fn is_active(&self) -> bool {
        self.window.is_some()
    }

    fn set_size(&mut self, width: u32, height: u32) {
        self.size = (width, height);
        if let Some(active) = &mut self.active {
            if let Err(error) = active.resize(width, height) {
                report("display", format!("{width}x{height}: {error}"));
            }
        }
    }

    fn render<F: FnOnce(&mut Self::ScenePainter<'_>)>(&mut self, draw: F) {
        if self.active.is_none() {
            self.open();
        }
        let Some(active) = &mut self.active else { return };
        let begin = Instant::now();
        active.cache.frame += 1;
        let context = active.context.take().unwrap();
        unsafe {
            context.dc.BeginDraw();
            context.dc.SetTransform(&Matrix3x2::identity());
            context.dc.Clear(Some(&color_f(self.background)));
        }
        let mut scene = D2dScene {
            gpu: &active.gpu,
            cache: &mut active.cache,
            resources: &mut self.resources,
            stack: vec![context],
            layers: Vec::with_capacity(16),
        };
        draw(&mut scene);
        while !scene.layers.is_empty() {
            scene.pop_layer();
        }
        let context = scene.stack.pop().unwrap();
        let painted = Instant::now();
        unsafe {
            let ended = context.dc.EndDraw(None, None);
            active.context = Some(context);
            DRAWN.set([begin, painted, Instant::now()]);
            let shown = watch("showing a frame", || active.swap_chain.Present(0, DXGI_PRESENT(0)).ok());
            if ended.is_err() || shown.is_err() {
                report("display", format!("{ended:?} {shown:?}"));
            }
            let improved = active.gpu.software && !active.gpu.dxgi_factory.IsCurrent().as_bool();
            if is_lost(&ended) || is_lost(&shown) || improved {
                return self.close();
            }
            watch("waiting for the display", || active.beat.wait(&active.swap_chain));
        }
        let frame = active.cache.frame;
        active.cache.images.retain(|_, (_, used)| frame - *used < IMAGE_IDLE_FRAMES);
        active.cache.gradients.retain(|_, (_, used)| frame - *used < IMAGE_IDLE_FRAMES);
        if active.cache.shadows.len() > SHADOW_CACHE_LIMIT {
            active.cache.shadows.retain(|_, s| frame - s.used < 30);
        }
    }
}
