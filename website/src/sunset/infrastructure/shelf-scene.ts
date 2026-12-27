import { AmbientLight, BoxGeometry, Color, DirectionalLight, Fog, Group, HemisphereLight, InstancedBufferAttribute, InstancedMesh, MathUtils, Mesh, MeshLambertMaterial, MeshStandardMaterial, Object3D, PerspectiveCamera, Scene, Vector3, WebGLRenderer } from 'three';
import { planShelf } from '../domain/shelf-plan';

export type Surface = { width: number; height: number; density: number; phone: boolean; calm: boolean };
export type ShelfState = { shelf: 'moving' | 'resting' | 'unavailable'; frames: number; pace: 'moving' | 'still'; size: string };
export type Screen = { width: number; height: number; top: number; sun: number };
export type ShelfScene = {
  aim: (target: { night?: number; finale?: number }) => void;
  point: (x: number, y: number) => void;
  leave: () => void;
  resize: (screen: Screen) => void;
  dispose: () => void;
};

const TONES = ['#22303f', '#2c3d4e', '#5b3a3c', '#7a4a3e', '#3d4b45', '#8a7560', '#1c2733', '#4a4256'];
const INTRO = 1.7;
const SLOW_FRAME = 30;

const caseShader = (material: MeshStandardMaterial | MeshLambertMaterial, uniforms: Record<string, { value: unknown }>) => {
  material.onBeforeCompile = (shader) => {
    Object.assign(shader.uniforms, uniforms);
    shader.vertexShader = shader.vertexShader
      .replace('#include <common>', '#include <common>\nattribute vec4 aCase;\nuniform float uTime;\nuniform float uFall;\nuniform vec3 uPointer;\nvarying vec3 vCase;\nvarying vec2 vFace;\nvarying float vFront;\nvarying float vTop;\nvarying float vWorldX;')
      .replace('#include <begin_vertex>', '#include <begin_vertex>\nvCase = aCase.xyz;\nvFace = uv;\nvFront = step(0.9, normal.z);\nvTop = step(0.9, normal.y);\nvWorldX = (modelMatrix * instanceMatrix * vec4(position, 1.0)).x;')
      .replace(
        '#include <project_vertex>',
        `vec3 middle = instanceMatrix[3].xyz;
        float landed = clamp((uTime - min(0.75, abs(middle.x) * 0.045) - aCase.z * 0.2) / 0.7, 0.0, 1.0);
        float fall = pow(1.0 - landed, 3.0);
        float away = length((middle.xy - uPointer.xy) * vec2(1.0, 0.7));
        float lift = uPointer.z * step(2.0, middle.z) * pow(max(0.0, 1.0 - away / 1.5), 2.0);
        vec3 arm = (instanceMatrix * vec4(transformed, 1.0)).xyz - middle;
        float roll = fall * aCase.w;
        arm.xy = mat2(cos(roll), sin(roll), -sin(roll), cos(roll)) * arm.xy;
        float tilt = -lift * 0.16;
        arm.yz = mat2(cos(tilt), sin(tilt), -sin(tilt), cos(tilt)) * arm.yz;
        vec4 mvPosition = modelViewMatrix * vec4(middle + arm + vec3(0.0, fall * uFall + lift * 0.16, lift * 0.75), 1.0);
        gl_Position = projectionMatrix * mvPosition;`,
      );
    shader.fragmentShader = shader.fragmentShader
      .replace('#include <common>', '#include <common>\nuniform float uNight;\nuniform float uSunX;\nuniform float uGlow;\nvarying float vTop;\nvarying vec3 vCase;\nvarying vec2 vFace;\nvarying float vFront;\nvarying float vWorldX;')
      .replace(
        '#include <emissivemap_fragment>',
        `#include <emissivemap_fragment>
        vec2 size = vCase.xy;
        vec2 edge = min(vFace, 1.0 - vFace) * size;
        float rim = 1.0 - smoothstep(0.0, 0.05, min(edge.x, edge.y));
        float nearSun = exp(-pow((vWorldX - uSunX) * 0.22, 2.0));
        totalEmissiveRadiance += vec3(1.0, 0.42, 0.2) * rim * nearSun * (1.0 - uNight) * 0.75;
        totalEmissiveRadiance += vec3(1.0, 0.36, 0.16) * uGlow * vTop * (0.28 + nearSun * 0.5) * (1.0 - uNight);
        float label = step(0.24, vFace.x) * step(vFace.x, 0.76) * step(0.36 + vCase.z * 0.2, vFace.y) * step(vFace.y, 0.86);
        vec2 dot2 = (vFace - vec2(0.5, 0.14)) * size;
        float badge = 1.0 - smoothstep(0.05, 0.06, length(dot2));
        float lit = smoothstep(vCase.z, vCase.z + 0.12, uNight * 0.62);
        vec3 lamp = mix(vec3(1.0, 0.45, 0.22), vec3(1.0, 0.82, 0.55), fract(vCase.z * 7.0));
        diffuseColor.rgb = mix(diffuseColor.rgb, diffuseColor.rgb * 1.7 + 0.03, vFront * max(label, badge));
        totalEmissiveRadiance += vFront * lamp * lit * (label * 0.75 + badge);`,
      );
  };
};

export const createShelfScene = async (canvas: HTMLCanvasElement | OffscreenCanvas, { width: across, height: down, density, phone, calm }: Surface, report: (state: ShelfState) => void): Promise<ShelfScene | undefined> => {
  const context = canvas.getContext('webgl2', { alpha: true, antialias: true, powerPreference: 'low-power' }) as WebGL2RenderingContext | null;
  if (!context) {
    report({ shelf: 'unavailable', frames: 0, pace: 'still', size: '' });
    return;
  }
  let still = calm;
  let sharpness = phone ? 1.5 : 1.75;
  const renderer = new WebGLRenderer({ canvas, context });
  const scene = new Scene();
  const camera = new PerspectiveCamera(32, 1, 1, 60);
  const shelf = new Group();
  scene.add(shelf);

  const uniforms = { uNight: { value: 0 }, uSunX: { value: 0 }, uTime: { value: 0 }, uFall: { value: 7 }, uGlow: { value: 0 }, uPointer: { value: new Vector3() } };
  const material = phone ? new MeshLambertMaterial() : new MeshStandardMaterial({ roughness: 0.62 });
  uniforms.uGlow.value = phone ? 1 : 0;
  caseShader(material, uniforms);
  const most = planShelf();
  const geometry = new BoxGeometry(1, 1, 1);
  const traits = new InstancedBufferAttribute(new Float32Array(most.cases.length * 4), 4);
  geometry.setAttribute('aCase', traits);
  const mesh = new InstancedMesh(geometry, material, most.cases.length);
  mesh.frustumCulled = false;
  const tones = TONES.map((tone) => new Color(tone));
  const wood = phone ? new MeshLambertMaterial({ color: '#1a2430' }) : new MeshStandardMaterial({ color: '#1a2430', roughness: 0.8 });
  const planks = new InstancedMesh(new BoxGeometry(1, 1, 1), wood, most.boards.length);
  planks.frustumCulled = false;
  const pose = new Object3D();
  const stock = (reach: number) => {
    const { cases, boards } = planShelf(reach);
    cases.forEach((c, i) => {
      pose.position.set(c.x, c.y, c.z);
      pose.rotation.set(0, 0, c.lean);
      pose.scale.set(c.width, c.height, c.depth);
      pose.updateMatrix();
      mesh.setMatrixAt(i, pose.matrix);
      mesh.setColorAt(i, tones[Math.floor(c.tone * tones.length)]);
      traits.setXYZW(i, c.width, c.height, c.light, c.tone - 0.5);
    });
    pose.rotation.set(0, 0, 0);
    boards.forEach((b, i) => {
      pose.position.set(b.x, b.y, b.z);
      pose.scale.set(b.width, b.height, b.depth);
      pose.updateMatrix();
      planks.setMatrixAt(i, pose.matrix);
    });
    mesh.count = cases.length;
    planks.count = boards.length;
    mesh.instanceMatrix.needsUpdate = planks.instanceMatrix.needsUpdate = traits.needsUpdate = mesh.instanceColor!.needsUpdate = true;
  };
  const ground = new Mesh(new BoxGeometry(60, 3, 13), wood);
  ground.position.set(0, -1.62, -1.6);
  shelf.add(mesh, planks, ground);

  const fill = new HemisphereLight('#9fb4cc', '#2a2024', 1.5);
  const sun = new DirectionalLight('#ff7a45', 5);
  scene.add(fill, sun, new AmbientLight('#5a6b80', 0.5));
  const dusk = new Color('#d58d70');
  const dark = new Color('#1a2534');
  scene.fog = new Fog(dusk.clone(), 17, 34);

  const goal = { night: 0, finale: 0, pointerX: 0, pointerY: 0, pointing: 0 };
  const now = { ...goal };
  let elapsed = 0;
  let last = 0;
  let request = 0;
  let frames = 0;
  let distance = 17;
  let pace = 0;
  let steps = 0;

  const aimPointer = () => {
    const { fullHeight, offsetY, height } = camera.view!;
    const y = (((now.pointerY - 1) * fullHeight) / 2 + offsetY) * (2 / height) + 1;
    const spot = new Vector3(now.pointerX, y, 0.5).unproject(camera).sub(camera.position).normalize();
    const reach = (3.8 - camera.position.z) / spot.z;
    uniforms.uPointer.value.set(camera.position.x + spot.x * reach - shelf.position.x, camera.position.y + spot.y * reach, now.pointing);
  };
  const soften = (step: number) => {
    pace += step;
    if (++steps < 10) return;
    if (pace / steps > 0.05) still = true;
    if (pace / steps > 0.022 && sharpness > 1.1) {
      sharpness = 1.1;
      renderer.setPixelRatio(Math.min(density, sharpness));
    }
    pace = steps = 0;
  };

  const tell = (shelf: 'moving' | 'resting') => report({ shelf, frames, pace: still ? 'still' : 'moving', size: `${canvas.width}x${canvas.height}` });
  const draw = (time: number) => {
    request = 0;
    const resumed = !last || time - last > 1000;
    const step = resumed ? 1 / 60 : (time - last) / 1000;
    if (resumed) pace = steps = 0;
    else soften(step);
    last = time;
    elapsed += step;
    let busy = !still && elapsed < INTRO;
    for (const key of ['night', 'finale', 'pointerX', 'pointerY', 'pointing'] as const) {
      const gap = goal[key] - now[key];
      if (still || Math.abs(gap) < 0.0015) now[key] = goal[key];
      else {
        now[key] += gap * (1 - Math.exp(-step * 7));
        busy = true;
      }
    }
    const back = distance - now.night * 1.2;
    const eye = MathUtils.lerp(0.45, now.finale < 0 ? 4.8 : -0.9, Math.abs(now.finale)) + Math.tan(MathUtils.degToRad(16)) * (back - 3);
    camera.position.set(now.pointerX * 0.5, eye + now.pointerY * 0.15, back);
    camera.lookAt(now.pointerX * 0.15, eye, 0);
    camera.updateMatrixWorld();
    if (now.pointing) aimPointer();
    else uniforms.uPointer.value.z = 0;
    uniforms.uTime.value = still ? INTRO : elapsed;
    uniforms.uNight.value = now.night;
    fill.intensity = MathUtils.lerp(1.5, 0.75, now.night);
    sun.intensity = 5 * (1 - now.night);
    (scene.fog as Fog).color.copy(dusk).lerp(dark, now.night);
    renderer.render(scene, camera);
    frames++;
    if (busy) request = requestAnimationFrame(draw);
    else {
      last = pace = steps = 0;
      tell('resting');
    }
  };
  const wake = () => {
    if (request) return;
    tell('moving');
    request = requestAnimationFrame(draw);
  };

  const timeOneFrame = async () => {
    const start = performance.now();
    renderer.render(scene, camera);
    const drawn = context.fenceSync(context.SYNC_GPU_COMMANDS_COMPLETE, 0)!;
    context.flush();
    while (context.getSyncParameter(drawn, context.SYNC_STATUS) !== context.SIGNALED && performance.now() - start < 3000) await new Promise((next) => setTimeout(next, 4));
    context.deleteSync(drawn);
    return performance.now() - start;
  };
  camera.position.set(0, 4, distance);
  camera.aspect = across / down;
  camera.updateProjectionMatrix();
  renderer.setPixelRatio(Math.min(density, sharpness));
  renderer.setSize(across, down, false);
  stock(8);
  uniforms.uTime.value = INTRO;
  await renderer.compileAsync(scene, camera);
  await timeOneFrame();
  if (Math.min(await timeOneFrame(), await timeOneFrame()) > SLOW_FRAME) {
    still = true;
    sharpness = 0.6;
  }
  elapsed = still ? INTRO : 0;

  return {
    aim: (target) => {
      const moved = (['night', 'finale'] as const).some((key) => target[key] !== undefined && target[key] !== goal[key]);
      Object.assign(goal, target);
      if (moved) wake();
    },
    point: (x, y) => {
      if (still) return;
      Object.assign(goal, { pointerX: x, pointerY: y, pointing: 1 });
      wake();
    },
    leave: () => {
      if (!goal.pointing) return;
      Object.assign(goal, { pointerX: 0, pointerY: 0, pointing: 0 });
      wake();
    },
    resize: ({ width, height, top, sun: share }) => {
      renderer.setPixelRatio(Math.min(density, sharpness));
      renderer.setSize(width, height - top, false);
      camera.aspect = width / height;
      camera.setViewOffset(width, height, 0, top, width, height - top);
      uniforms.uFall.value = top ? -2.6 : 7;
      distance = camera.aspect < 1 ? 21 : 17;
      camera.updateProjectionMatrix();
      const half = Math.tan(MathUtils.degToRad(16)) * distance * camera.aspect;
      shelf.position.x = (share * 2 - 1) * half;
      stock(Math.tan(MathUtils.degToRad(16)) * (distance + 6) * camera.aspect + Math.abs(shelf.position.x) + 1);
      uniforms.uSunX.value = shelf.position.x;
      sun.position.set(shelf.position.x, 5, -12);
      sun.target.position.set(shelf.position.x, 0, 4);
      sun.target.updateMatrixWorld();
      wake();
    },
    dispose: () => {
      cancelAnimationFrame(request);
      geometry.dispose();
      material.dispose();
      planks.geometry.dispose();
      ground.geometry.dispose();
      wood.dispose();
      renderer.dispose();
    },
  };
};
