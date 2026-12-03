// Standalone WebGL demonstration, not a Unity/WebGL export or a real server match.
import * as THREE from 'three';
import { OrbitControls } from 'three/addons/controls/OrbitControls.js';

class CricketGround {
  constructor(canvas) {
    this.canvas = canvas;
    this.disposed = false;
    this.scene = new THREE.Scene();
    this.scene.background = new THREE.Color('#152b3c');
    this.scene.fog = new THREE.Fog('#152b3c', 105, 230);
    this.renderer = new THREE.WebGLRenderer({ canvas, antialias: true, powerPreference: 'low-power' });
    this.renderer.setPixelRatio(Math.min(window.devicePixelRatio || 1, 1.5));
    this.renderer.shadowMap.enabled = true;
    this.renderer.shadowMap.type = THREE.PCFSoftShadowMap;
    this.renderer.outputColorSpace = THREE.SRGBColorSpace;
    this.renderer.toneMapping = THREE.ACESFilmicToneMapping;
    this.renderer.toneMappingExposure = 1.2;
    this.camera = new THREE.PerspectiveCamera(46, 1, .1, 300);
    this.controls = new OrbitControls(this.camera, canvas);
    this.controls.enableDamping = true;
    this.controls.enablePan = false;
    this.controls.minDistance = 8;
    this.controls.maxDistance = 115;
    this.controls.minPolarAngle = .12;
    this.controls.maxPolarAngle = Math.PI * .475;
    this.controls.target.set(0, 1, 0);
    this.scene.add(new THREE.HemisphereLight('#e1ecff', '#374b2c', 2.3));
    const sun = new THREE.DirectionalLight('#ffe7bd', 3.5);
    sun.position.set(-22, 45, 18);
    sun.castShadow = true;
    sun.shadow.mapSize.set(1024, 1024);
    Object.assign(sun.shadow.camera, { left: -38, right: 38, top: 38, bottom: -38, near: 1, far: 130 });
    sun.shadow.bias = -.0006;
    sun.shadow.normalBias = .025;
    this.scene.add(sun);
    this.materials = {};
    this.material = (color, extra = {}) => {
      const key = color + JSON.stringify(extra);
      return this.materials[key] ||= new THREE.MeshStandardMaterial({ color, roughness: .85, ...extra });
    };
    this.buildGround();
    this.buildStadium();
    this.buildPlayers();
    this.ball = new THREE.Mesh(new THREE.SphereGeometry(.13, 16, 12), this.material('#d32d33', { roughness: .4 }));
    this.ball.castShadow = true;
    this.ball.visible = false;
    const seam = new THREE.Mesh(new THREE.TorusGeometry(.132, .009, 4, 28), this.material('#f5d9cb'));
    this.ball.add(seam);
    this.scene.add(this.ball);
    this.delivery = null;
    this.setCamera('pitch');
    this.resize = () => {
      const w = Math.max(1, canvas.clientWidth), h = Math.max(1, canvas.clientHeight);
      this.renderer.setSize(w, h, false);
      this.camera.aspect = w / h;
      this.camera.updateProjectionMatrix();
    };
    this.resize();
    this.observer = new ResizeObserver(this.resize);
    this.observer.observe(canvas);
    this.onContextLost = event => {
      event.preventDefault();
      this.renderer.setAnimationLoop(null);
      this.notice('3D graphics paused. Refresh the preview to restore it.');
    };
    canvas.addEventListener('webglcontextlost', this.onContextLost);
    this.renderer.setAnimationLoop(() => {
      if (this.disposed) return;
      this.controls.update();
      this.renderer.render(this.scene, this.camera);
    });
  }

  mesh(geometry, material, x = 0, y = 0, z = 0, parent = this.scene) {
    const object = new THREE.Mesh(geometry, material);
    object.position.set(x, y, z);
    object.receiveShadow = true;
    parent.add(object);
    return object;
  }

  box(w, h, d, color, x, y, z, parent) {
    return this.mesh(new THREE.BoxGeometry(w, h, d), this.material(color), x, y, z, parent);
  }

  flatRing(inner, outer, color, y) {
    const ring = this.mesh(new THREE.RingGeometry(inner, outer, 128), this.material(color), 0, y, 0);
    ring.rotation.x = -Math.PI / 2;
    return ring;
  }

  buildGround() {
    const ground = this.mesh(new THREE.CylinderGeometry(64, 64, .6, 128), this.material('#287343'), 0, -.34, 0);
    ground.receiveShadow = true;
    // Alternating mown strips, clipped to the circular field.
    for (let x = -60; x <= 60; x += 6) {
      const x0 = x - 3, x1 = Math.min(63, x + 3);
      const z0 = Math.sqrt(Math.max(0, 63 * 63 - x0 * x0));
      const z1 = Math.sqrt(Math.max(0, 63 * 63 - x1 * x1));
      const geo = new THREE.BufferGeometry();
      geo.setAttribute('position', new THREE.Float32BufferAttribute([x0,.002,-z0,x0,.002,z0,x1,.002,-z1,x1,.002,-z1,x0,.002,z0,x1,.002,z1], 3));
      geo.computeVertexNormals();
      this.mesh(geo, this.material((x + 60) % 12 ? '#317f49' : '#276d40'));
    }
    this.flatRing(60.8, 61.05, '#efe1b4', .025);
    this.flatRing(27.2, 27.3, '#b1c3a2', .03);
    this.flatRing(64, 68, '#193f39', -.02);
    const pitch = this.box(3.15, .045, 20.12, '#c2a775', 0, .04, 0);
    const textureCanvas = document.createElement('canvas');
    textureCanvas.width = 128; textureCanvas.height = 512;
    const ctx = textureCanvas.getContext('2d');
    ctx.fillStyle = '#c2a775'; ctx.fillRect(0, 0, 128, 512);
    let seed = 17;
    for (let i = 0; i < 5000; i++) {
      seed = (Math.imul(seed, 1664525) + 1013904223) >>> 0;
      const x = (seed >>> 8) % 128;
      seed = (Math.imul(seed, 1664525) + 1013904223) >>> 0;
      ctx.fillStyle = i % 3 ? '#6f54221b' : '#f5e4bf35';
      ctx.fillRect(x, (seed >>> 8) % 512, 1 + i % 3, 2 + i % 6);
    }
    const texture = new THREE.CanvasTexture(textureCanvas);
    texture.colorSpace = THREE.SRGBColorSpace;
    const pitchMaterial = new THREE.MeshStandardMaterial({ map: texture, roughness: 1 });
    this.materials.pitch = pitchMaterial;
    const surface = this.mesh(new THREE.PlaneGeometry(3.14, 20.1), pitchMaterial, 0, .065, 0);
    surface.rotation.x = -Math.PI / 2;
    for (const z of [-10.06, 10.06]) {
      this.box(4.1, .009, .075, '#fff2cd', 0, .078, z > 0 ? z - 1.22 : z + 1.22);
      this.box(2.65, .009, .06, '#fff2cd', 0, .078, z);
      for (const x of [-1.32, 1.32]) this.box(.055, .009, 2.5, '#fff2cd', x, .078, z > 0 ? 9.3 : -9.3);
      const stumps = new THREE.Group();
      for (const x of [-.115, 0, .115]) {
        const stump = this.mesh(new THREE.CylinderGeometry(.025, .028, .72, 8), this.material('#f1dfb6'), x, .43, z, stumps);
        stump.castShadow = true;
      }
      this.box(.34, .025, .025, '#f1dfb6', 0, .803, z, stumps);
      this.scene.add(stumps);
    }
  }

  buildStadium() {
    // Five actual geometry tiers rather than a flat stadium illustration.
    for (let tier = 0; tier < 5; tier++) {
      this.flatRing(68 + tier * 2.4, 70.3 + tier * 2.4, tier % 2 ? '#60717c' : '#465d6d', 1 + tier * 1.35);
      const wall = this.mesh(new THREE.CylinderGeometry(70.2+tier*2.4,70.2+tier*2.4,1.3,96,1,true), this.material('#344d60', { side: THREE.DoubleSide }), 0, .4+tier*1.35, 0);
    }
    const seatGeo = new THREE.BoxGeometry(.68, .48, .65);
    const seats = new THREE.InstancedMesh(seatGeo, this.material('#7d849a'), 840);
    const dummy = new THREE.Object3D();
    for (let i = 0; i < 840; i++) {
      const tier = Math.floor(i / 168), angle = (i % 168) * Math.PI * 2 / 168;
      const radius = 69 + tier * 2.4;
      dummy.position.set(Math.sin(angle) * radius, 1.25 + tier * 1.35, Math.cos(angle) * radius);
      dummy.rotation.y = angle;
      dummy.updateMatrix(); seats.setMatrixAt(i, dummy.matrix);
      seats.setColorAt(i, new THREE.Color(['#5d78a8','#dec475','#c28d87','#9ca7bc'][i%4]));
    }
    this.scene.add(seats);
    const outer = this.mesh(new THREE.CylinderGeometry(82,82,9,96,1,true), this.material('#203a50',{side:THREE.DoubleSide}),0,3.8,0);
    const roof = this.flatRing(76, 84, '#8a9aa8', 10);
    roof.material.side = THREE.DoubleSide;
    this.flatRing(67.7,68.1,'#e7ba62',1.8);
    for (const [x,z] of [[-48,-48],[48,-48],[-48,48],[48,48]]) {
      this.mesh(new THREE.CylinderGeometry(.25,.4,24,8),this.material('#738896'),x,12,z);
      const lamps = this.box(5, 2.3, .5, '#cbd0c0', x, 24, z);
      lamps.lookAt(0, 18, 0);
      const face = this.mesh(new THREE.PlaneGeometry(4.5,1.8),this.material('#fff8d6',{emissive:'#fff5c4',emissiveIntensity:2}),0,0,.26,lamps);
    }
    // Site boards, built with local text textures (no network assets).
    for (const z of [-66,66]) {
      const board = this.box(17,3,.4,'#172b40',0,3,z);
      const canvas = document.createElement('canvas');canvas.width=768;canvas.height=128;
      const ctx=canvas.getContext('2d');ctx.fillStyle='#172b40';ctx.fillRect(0,0,768,128);
      ctx.fillStyle='#f0c46b';ctx.font='bold 46px sans-serif';ctx.textAlign='center';ctx.fillText('KINGS OF CRICKET',384,62);
      ctx.fillStyle='#b7c7da';ctx.font='24px sans-serif';ctx.fillText('BROWSER 3D DEMO',384,103);
      const texture=new THREE.CanvasTexture(canvas);texture.colorSpace=THREE.SRGBColorSpace;
      const material=new THREE.MeshBasicMaterial({map:texture});this.materials['board'+z]=material;
      const front=this.mesh(new THREE.PlaneGeometry(16.9,2.9),material,0,3,z>0?z-.22:z+.22);
      if(z>0)front.rotation.y=Math.PI;
    }
  }

  player(x, z, shirt, yaw = 0, batter = false) {
    const player = new THREE.Group(); player.position.set(x,.07,z);player.rotation.y=yaw;
    const pants = '#e8e4d5', skin = '#ae7756';
    const torso=this.box(.48,.65,.28,shirt,0,1.12,0,player);torso.castShadow=true;
    const head=this.mesh(new THREE.SphereGeometry(.18,12,10),this.material(skin),0,1.65,0,player);head.castShadow=true;
    const helmet=this.mesh(new THREE.SphereGeometry(.195,12,8,0,Math.PI*2,0,Math.PI*.6),this.material(batter?'#172e54':shirt),0,1.7,0,player);
    for(const side of [-1,1]) {
      const leg=this.box(.18,.73,.2,pants,side*.14,.48,0,player);leg.castShadow=true;
      this.box(.2,.12,.35,'#e9e5d7',side*.14,.1,.07,player);
      if(batter)this.box(.16,.45,.12,'#f6efcf',side*.14,.42,.15,player);
      const arm=this.box(.15,.55,.16,shirt,side*.32,1.14,.015,player);arm.rotation.z=side*.12;
      this.mesh(new THREE.SphereGeometry(.083,8,6),this.material(skin),side*.36,.86,.015,player);
    }
    if(batter) {
      const batPivot=new THREE.Group();batPivot.position.set(.34,1.02,.15);batPivot.rotation.z=-.18;
      const blade=this.box(.15,.62,.065,'#e6c48e',0,-.38,0,batPivot);blade.castShadow=true;
      this.box(.045,.3,.045,'#473e4c',0,.02,0,batPivot);
      player.add(batPivot);this.batPivot=batPivot;
    }
    this.scene.add(player);
    return player;
  }

  buildPlayers() {
    this.batter = this.player(-.42,8.7,'#f2bf56',Math.PI,true);
    this.bowler = this.player(.25,-9,'#8d8fd2');
    this.player(.1,12.3,'#8d8fd2',Math.PI);
    this.player(1,-8.8,'#f2bf56');
    this.player(0,-14.5,'#dfe4e5');
    for(const [x,z] of [[-19,8],[20,6],[-25,-12],[22,-17],[0,-36],[-40,15],[37,24],[15,40],[-10,43]])this.player(x,z,'#8d8fd2',Math.atan2(-x,-z));
  }

  setCamera(view) {
    const presets = { pitch: [15,15,23,0,.6,0], batting: [.7,4.3,17,0,1,-3], bowling: [1,4.7,-20,0,1,4], stadium: [66,58,70,0,0,0] };
    const p=presets[view]||presets.pitch;
    this.camera.position.set(p[0],p[1],p[2]);this.controls.target.set(p[3],p[4],p[5]);this.controls.update();
  }

  update(progress = -1, hit = false) {
    if(this.disposed)return;
    this.ball.visible = progress >= 0;
    this.batPivot.rotation.z = hit ? -1.45 + Math.min(1,progress)*1.1 : -.18;
    if(progress<0)return;
    if(hit) {
      this.ball.position.set(progress*40,1+Math.sin(Math.min(progress,1)*Math.PI)*14,8.4-progress*43);
    } else {
      const p=Math.min(progress,1.2), bounce=.64;
      const z=THREE.MathUtils.lerp(-8.7,8.5,p);
      const y=p<=bounce?THREE.MathUtils.lerp(2.2,.12,p/bounce):.12+Math.sin(Math.min(1,(p-bounce)/(1-bounce))*Math.PI*.5)*.85;
      this.ball.position.set(.12+.08*Math.sin(p*Math.PI),y,z);
    }
    this.ball.rotation.x=progress*18;
  }

  notice(text) { const label=this.canvas.parentElement?.querySelector('.ground-label');if(label)label.textContent=text; }

  destroy() {
    if(this.disposed)return;
    this.disposed=true;this.renderer.setAnimationLoop(null);this.observer.disconnect();this.controls.dispose();
    this.canvas.removeEventListener('webglcontextlost',this.onContextLost);
    const geometries=new Set(),materials=new Set(),textures=new Set();
    this.scene.traverse(o=>{if(o.geometry)geometries.add(o.geometry);for(const m of Array.isArray(o.material)?o.material:o.material?[o.material]:[]){materials.add(m);if(m.map)textures.add(m.map);}});
    geometries.forEach(g=>g.dispose());textures.forEach(t=>t.dispose());materials.forEach(m=>m.dispose());
    this.renderer.dispose();this.renderer.forceContextLoss();
  }
}
window.KocGround3D=CricketGround;
