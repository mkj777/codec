use std::cell::RefCell;
use std::collections::HashMap;
use std::rc::Rc;
use std::sync::Arc;
use std::sync::atomic::{AtomicBool, Ordering};

use anyrender::{AntiAliasing, Paint, PaintScene, RenderContext, ResourceId, Scene};
use blitz_dom::Widget;
use blitz_dom::node::ComputedStyles;
use blitz_shell::{BlitzShellEvent, BlitzShellProxy};
use blitz_traits::node_id::NodeId;
use kurbo::{Affine, Rect};
use peniko::{Fill, ImageBrush, ImageSampler};
use windows::Foundation::{TimeSpan, TypedEventHandler, Uri};
use windows::Graphics::DirectX::Direct3D11::IDirect3DSurface;
use windows::Media::Core::MediaSource;
use windows::Media::Playback::{MediaPlaybackState, MediaPlayer};
use windows::Win32::Foundation::HMODULE;
use windows::Win32::Graphics::Direct2D::{ID2D1BitmapBrush1, ID2D1DeviceContext};
use windows::Win32::Graphics::Direct3D::D3D_DRIVER_TYPE_HARDWARE;
use windows::Win32::Graphics::Direct3D11::*;
use windows::Win32::Graphics::Dxgi::Common::{DXGI_FORMAT_B8G8R8A8_UNORM, DXGI_SAMPLE_DESC};
use windows::Win32::Graphics::Dxgi::{IDXGIResource, IDXGISurface};
use windows::Win32::System::WinRT::Direct3D11::CreateDirect3D11SurfaceFromDXGISurface;
use windows::core::{HSTRING, Interface, Result};

use crate::render::Gpu;

const TICKS: f64 = 10_000_000.0;

/// Sent to the window when a video has a new frame.
pub struct FrameReady;

/// The players behind the `<video>` elements of the page.
pub struct Videos {
    proxy: BlitzShellProxy,
    players: RefCell<HashMap<NodeId, MediaPlayer>>,
}

impl Videos {
    pub fn new(proxy: BlitzShellProxy) -> Self {
        Self { proxy, players: RefCell::default() }
    }

    /// Reads or changes the state of a video; times are seconds.
    pub fn control(&self, node: NodeId, action: &str, value: f64) -> f64 {
        let players = self.players.borrow();
        let Some(player) = players.get(&node) else { return 0.0 };
        let answer = || -> Result<f64> {
            let session = player.PlaybackSession()?;
            match action {
                "play" => player.Play()?,
                "pause" => player.Pause()?,
                "seek" => session.SetPosition(TimeSpan { duration: (value * TICKS) as i64 })?,
                "time" => return Ok(session.Position()?.duration as f64 / TICKS),
                "length" => return Ok(session.NaturalDuration()?.duration as f64 / TICKS),
                "playing" => return Ok((session.PlaybackState()? == MediaPlaybackState::Playing) as u8 as f64),
                _ => {}
            }
            Ok(0.0)
        };
        answer().unwrap_or(0.0)
    }

    fn open(&self, node: NodeId, address: &str) -> Result<(MediaPlayer, Arc<AtomicBool>)> {
        let player = MediaPlayer::new()?;
        player.SetAutoPlay(false)?;
        player.SetIsVideoFrameServerEnabled(true)?;
        player.CommandManager()?.SetIsEnabled(false)?;
        let fresh = Arc::new(AtomicBool::new(false));
        let (seen, proxy) = (fresh.clone(), self.proxy.clone());
        player.VideoFrameAvailable(&TypedEventHandler::new(move |_, _| {
            if !seen.swap(true, Ordering::Relaxed) {
                proxy.send_event(BlitzShellEvent::embedder_event(FrameReady));
            }
            Ok(())
        }))?;
        player.SetSource(&MediaSource::CreateFromUri(&Uri::CreateUri(&HSTRING::from(address))?)?)?;
        self.players.borrow_mut().insert(node, player.clone());
        Ok((player, fresh))
    }
}

/// A `<video>`: Windows decodes it on the graphics card, frame by frame into one texture.
pub struct Video {
    videos: Rc<Videos>,
    node: NodeId,
    player: Option<(MediaPlayer, Arc<AtomicBool>)>,
    shown: Option<(ResourceId, u32, u32)>,
}

impl Video {
    pub fn new(videos: Rc<Videos>, node: NodeId) -> Self {
        Self { videos, node, player: None, shown: None }
    }

    fn close(&mut self) {
        self.videos.players.borrow_mut().remove(&self.node);
        if let Some((player, _)) = self.player.take() {
            let _ = player.Close();
        }
    }
}

impl Drop for Video {
    fn drop(&mut self) {
        self.close();
    }
}

impl Widget for Video {
    fn attribute_changed(&mut self, name: &str, _: Option<&str>, value: Option<&str>) {
        if name == "data-src" {
            self.close();
            self.player = value.and_then(|address| self.videos.open(self.node, address).ok());
        }
    }

    fn takes_input(&self) -> bool {
        false
    }

    fn paint(&mut self, ctx: &mut dyn RenderContext, _: &ComputedStyles, width: u32, height: u32, _: f64) -> Scene {
        let mut scene = Scene::new();
        let Some((player, fresh)) = &self.player else { return scene };
        let natural = player.PlaybackSession().and_then(|s| Ok((s.NaturalVideoWidth()?, s.NaturalVideoHeight()?)));
        let Ok((w, h)) = natural else { return scene };
        if w == 0 || h == 0 || width == 0 || height == 0 {
            return scene;
        }
        let fit = (width as f64 / w as f64).min(height as f64 / h as f64);
        let size = (((w as f64 * fit).round() as u32).max(2), ((h as f64 * fit).round() as u32).max(2));
        if self.shown.is_none_or(|(_, w, h)| (w, h) != size) {
            if let Some((old, ..)) = self.shown.take() {
                ctx.unregister_resource(old);
            }
            fresh.store(true, Ordering::Relaxed);
            let frames = Frames { player: player.clone(), fresh: fresh.clone(), size, target: None };
            self.shown = ctx.try_register_custom_resource(Box::new(frames)).ok().map(|id| (id, size.0, size.1));
        }
        let Some((image, w, h)) = self.shown else { return scene };
        let origin = ((width - w.min(width)) as f64 / 2.0, (height - h.min(height)) as f64 / 2.0);
        scene.fill(
            Fill::NonZero,
            Affine::IDENTITY,
            Paint::Resource(ImageBrush { image, sampler: ImageSampler::default() }),
            Some(Affine::translate(origin)),
            &Rect::new(origin.0, origin.1, origin.0 + w as f64, origin.1 + h as f64),
            AntiAliasing::Enabled,
        );
        scene
    }
}

struct Target {
    context: ID3D11DeviceContext,
    surface: IDirect3DSurface,
    brush: ID2D1BitmapBrush1,
}

/// The newest frame of a video as a texture that both the decoder and the window can use.
pub struct Frames {
    player: MediaPlayer,
    fresh: Arc<AtomicBool>,
    size: (u32, u32),
    target: Option<Target>,
}

impl Frames {
    /// The next frame gets a new texture, after the graphics device of the last one is gone.
    pub fn lose(&mut self) {
        self.target = None;
        self.fresh.store(true, Ordering::Relaxed);
    }

    pub fn brush(&mut self, gpu: &Gpu, dc: &ID2D1DeviceContext) -> Option<ID2D1BitmapBrush1> {
        if self.target.is_none() {
            self.target = self.create(gpu, dc).ok();
        }
        let target = self.target.as_ref()?;
        if self.fresh.swap(false, Ordering::Relaxed) {
            self.player.CopyFrameToVideoSurface(&target.surface).ok()?;
            unsafe { target.context.Flush() };
        }
        Some(target.brush.clone())
    }

    /// The decoder works on its own threads, so it gets its own device; the window's is single-threaded.
    fn create(&self, gpu: &Gpu, dc: &ID2D1DeviceContext) -> Result<Target> {
        unsafe {
            let (mut device, mut context) = (None, None);
            D3D11CreateDevice(
                None,
                D3D_DRIVER_TYPE_HARDWARE,
                HMODULE::default(),
                D3D11_CREATE_DEVICE_BGRA_SUPPORT | D3D11_CREATE_DEVICE_VIDEO_SUPPORT,
                None,
                D3D11_SDK_VERSION,
                Some(&mut device),
                None,
                Some(&mut context),
            )?;
            let (device, context) = (device.unwrap(), context.unwrap());
            let shape = D3D11_TEXTURE2D_DESC {
                Width: self.size.0,
                Height: self.size.1,
                MipLevels: 1,
                ArraySize: 1,
                Format: DXGI_FORMAT_B8G8R8A8_UNORM,
                SampleDesc: DXGI_SAMPLE_DESC { Count: 1, Quality: 0 },
                Usage: D3D11_USAGE_DEFAULT,
                BindFlags: (D3D11_BIND_RENDER_TARGET.0 | D3D11_BIND_SHADER_RESOURCE.0) as u32,
                CPUAccessFlags: 0,
                MiscFlags: D3D11_RESOURCE_MISC_SHARED.0 as u32,
            };
            let mut texture = None;
            device.CreateTexture2D(&shape, None, Some(&mut texture))?;
            let texture: ID3D11Texture2D = texture.unwrap();
            let surface = CreateDirect3D11SurfaceFromDXGISurface(&texture.cast::<IDXGISurface>()?)?.cast()?;
            let handle = texture.cast::<IDXGIResource>()?.GetSharedHandle()?;
            let mut shared: Option<ID3D11Texture2D> = None;
            gpu.d3d.OpenSharedResource(handle, &mut shared)?;
            let bitmap = dc.CreateBitmapFromDxgiSurface(&shared.unwrap().cast::<IDXGISurface>()?, None)?;
            let brush = dc.CreateBitmapBrush(&bitmap, None, None)?;
            Ok(Target { context, surface, brush })
        }
    }
}
