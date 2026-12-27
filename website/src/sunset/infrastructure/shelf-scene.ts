import { AmbientLight, BoxGeometry, Color, DirectionalLight, Fog, Group, HemisphereLight, InstancedBufferAttribute, InstancedMesh, MathUtils, Mesh, MeshStandardMaterial, Object3D, PerspectiveCamera, Scene, Vector2, Vector3, WebGLRenderer } from 'three';
import { planShelf } from '../domain/shelf-plan';

export type ShelfScene = {
  aim: (target: { night?: number; finale?: number }) => void;
  point: (x: number, y: number) => void;
  leave: () => void;
  resize: (sunX: number) => void;
  dispose: () => void;
};

const TONES = ['#22303f', '#2c3d4e', '#5b3a3c', '#7a4a3e', '#3d4b45', '#8a7560', '#1c2733', '#4a4256'];
const INTRO = 1.7;
const SLOW_FRAME = 45;

const caseShader = (material: MeshStandardMaterial, uniforms: Record<string, { value: unknown }>) => {
  material.onBeforeCompile = (shader) => {
    Object.assign(shader.uniforms, uniforms);
    shader.vertexShader = shader.vertexShader
      .replace('#include <common>', '#include <common>\nattribute vec3 aCase;\nvarying vec3 vCase;\nvarying vec2 vFace;\nvarying float vFront;\nvarying float vWorldX;')
      .replace('#include <begin_vertex>', '#include <begin_vertex>\nvCase = aCase;\nvFace = uv;\nvFront = step(0.9, normal.z);\nvWorldX = (modelMatrix * instanceMatrix * vec4(position, 1.0)).x;');
    shader.fragmentShader = shader.fragmentShader
      .replace('#include <common>', '#include <common>\nuniform float uNight;\nuniform float uSunX;\nvarying vec3 vCase;\nvarying vec2 vFace;\nvarying float vFront;\nvarying float vWorldX;')
      .replace(
        '#include <emissivemap_fragment>',
        `#include <emissivemap_fragment>
        vec2 size = vCase.xy;
        vec2 edge = min(vFace, 1.0 - vFace) * size;
        float rim = 1.0 - smoothstep(0.0, 0.05, min(edge.x, edge.y));
        float nearSun = exp(-pow((vWorldX - uSunX) * 0.22, 2.0));
        totalEmissiveRadiance += vec3(1.0, 0.42, 0.2) * rim * nearSun * (1.0 - uNight) * 0.75;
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

export const createShelfScene = async (canvas: HTMLCanvasElement, calm: boolean): Promise<ShelfScene> => {
  let still = calm;
  let sharpness = 1;
  const renderer = new WebGLRenderer({ canvas, alpha: true, antialias: true, powerPreference: 'low-power' });
  const scene = new Scene();
  const camera = new PerspectiveCamera(32, 1, 1, 60);
  const shelf = new Group();
  scene.add(shelf);

  const { cases, boards } = planShelf();
  const uniforms = { uNight: { value: 0 }, uSunX: { value: 0 } };
  const material = new MeshStandardMaterial({ roughness: 0.62 });
  caseShader(material, uniforms);
  const geometry = new BoxGeometry(1, 1, 1);
  const mesh = new InstancedMesh(geometry, material, cases.length);
  mesh.frustumCulled = false;
  geometry.setAttribute('aCase', new InstancedBufferAttribute(new Float32Array(cases.flatMap((c) => [c.width, c.height, c.light])), 3));
  cases.forEach((c, i) => mesh.setColorAt(i, new Color(TONES[Math.floor(c.tone * TONES.length)])));
  const wood = new MeshStandardMaterial({ color: '#1a2430', roughness: 0.8 });
  const planks = new InstancedMesh(new BoxGeometry(1, 1, 1), wood, boards.length);
  planks.frustumCulled = false;
  const pose = new Object3D();
  boards.forEach((b, i) => {
    pose.position.set(b.x, b.y, b.z);
    pose.scale.set(b.width, b.height, b.depth);
    pose.updateMatrix();
    planks.setMatrixAt(i, pose.matrix);
  });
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
  const lift = new Float32Array(cases.length);
  let elapsed = 0;
  let last = 0;
  let request = 0;
  let frames = 0;
  let distance = 17;
  let sunShare = 0.5;

  const place = (step: number) => {
    const spot = new Vector3(now.pointerX, now.pointerY, 0.5).unproject(camera).sub(camera.position).normalize();
    const reach = (3.8 - camera.position.z) / spot.z;
    const atX = camera.position.x + spot.x * reach - shelf.position.x;
    const atY = camera.position.y + spot.y * reach;
    let busy = false;
    cases.forEach((c, i) => {
      const away = Math.hypot(c.x - atX, (c.y - atY) * 0.7);
      const wanted = goal.pointing && c.z > 2 ? Math.max(0, 1 - away / 1.5) ** 2 : 0;
      lift[i] += (wanted - lift[i]) * (1 - Math.exp(-step * 10));
      if (Math.abs(wanted - lift[i]) > 0.004) busy = true;
      else lift[i] = wanted;
      const start = Math.min(0.75, Math.abs(c.x) * 0.045) + c.light * 0.2;
      const t = MathUtils.clamp((elapsed - start) / 0.7, 0, 1);
      const fall = (1 - t) ** 3;
      pose.position.set(c.x, c.y + fall * 7 + lift[i] * 0.16, c.z + lift[i] * 0.75);
      pose.rotation.set(-lift[i] * 0.16, 0, c.lean + fall * (c.tone - 0.5));
      pose.scale.set(c.width, c.height, c.depth);
      pose.updateMatrix();
      mesh.setMatrixAt(i, pose.matrix);
    });
    mesh.instanceMatrix.needsUpdate = true;
    return busy;
  };

  const draw = (time: number) => {
    request = 0;
    const step = last ? (time - last) / 1000 : 1 / 60;
    last = time;
    elapsed += step;
    let busy = elapsed < INTRO;
    for (const key of ['night', 'finale', 'pointerX', 'pointerY'] as const) {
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
    if (place(step)) busy = true;
    uniforms.uNight.value = now.night;
    fill.intensity = MathUtils.lerp(1.5, 0.75, now.night);
    sun.intensity = 5 * (1 - now.night);
    (scene.fog as Fog).color.copy(dusk).lerp(dark, now.night);
    renderer.render(scene, camera);
    canvas.dataset.frames = String(++frames);
    if (busy) request = requestAnimationFrame(draw);
    else {
      last = 0;
      canvas.dataset.shelf = 'resting';
    }
  };
  const wake = () => {
    if (request) return;
    canvas.dataset.shelf = 'moving';
    request = requestAnimationFrame(draw);
  };

  const timeOneFrame = () => {
    const gl = renderer.getContext();
    const start = performance.now();
    renderer.render(scene, camera);
    gl.readPixels(0, 0, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array(4));
    return performance.now() - start;
  };
  camera.position.set(0, 4, distance);
  camera.aspect = canvas.clientWidth / canvas.clientHeight;
  camera.updateProjectionMatrix();
  renderer.setSize(canvas.clientWidth / 2, canvas.clientHeight / 2, false);
  elapsed = INTRO;
  place(0);
  await renderer.compileAsync(scene, camera);
  timeOneFrame();
  if (timeOneFrame() * 4 > SLOW_FRAME) {
    still = true;
    sharpness = 0.6;
  } else sharpness = 1.75;
  canvas.dataset.pace = still ? 'still' : 'moving';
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
    resize: (share) => {
      const size = new Vector2(canvas.clientWidth, canvas.clientHeight);
      sunShare = share;
      renderer.setPixelRatio(Math.min(devicePixelRatio, sharpness));
      renderer.setSize(size.x, size.y, false);
      camera.aspect = size.x / size.y;
      distance = camera.aspect < 1 ? 21 : 17;
      camera.updateProjectionMatrix();
      const half = Math.tan(MathUtils.degToRad(16)) * distance * camera.aspect;
      shelf.position.x = (sunShare * 2 - 1) * half;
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
