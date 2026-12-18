// Escanea Assets/Scripts y genera architecture.json para el mapa de arquitectura (index.html).
// Uso (desde la raíz del repo):  node Tools/arquitectura/scan.mjs
// Sin dependencias: solo Node 18+.
//
// Qué saca de cada .cs: tipos declarados, herencia, qué tipos de otros archivos usa (y cómo),
// métodos de ciclo de Unity, señales a revisar (Find*, GetComponent en Update, singletons...).
// Valida flows.json: un paso que apunta a un archivo o método que ya no existe sale marcado.
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const root = path.resolve(here, '..', '..');
const scriptsDir = path.join(root, 'Assets', 'Scripts');

const walk = d => fs.readdirSync(d, { withFileTypes: true }).flatMap(e =>
  e.isDirectory() ? walk(path.join(d, e.name)) : e.name.endsWith('.cs') ? [path.join(d, e.name)] : []);

// Quita comentarios y cadenas para no contar nombres que solo aparecen en texto.
function strip(src) {
  return src
    .replace(/\/\*[\s\S]*?\*\//g, m => m.replace(/[^\n]/g, ' '))
    .replace(/\/\/[^\n]*/g, '')
    .replace(/@"(?:[^"]|"")*"/g, '""')
    .replace(/\$?"(?:\\.|[^"\\\n])*"/g, '""')
    .replace(/'(?:\\.|[^'\\\n])'/g, "''");
}

const UNITY_LIFECYCLE = ['Awake', 'OnEnable', 'Start', 'Update', 'FixedUpdate', 'LateUpdate', 'OnDisable', 'OnDestroy',
  'OnTriggerEnter2D', 'OnTriggerExit2D', 'OnTriggerStay2D', 'OnCollisionEnter2D', 'OnCollisionExit2D', 'OnCollisionStay2D'];

const files = walk(scriptsDir).sort();
const recs = files.map(abs => {
  const rel = path.relative(scriptsDir, abs).split(path.sep).join('/');
  const raw = fs.readFileSync(abs, 'utf8');
  const code = strip(raw);
  const parts = rel.split('/');
  const module = parts.length > 1 ? parts[0] : '(raíz)';
  const sub = parts.length > 2 ? parts[1] : '';
  const types = [];
  const bases = [];
  const declRe = /\b(?:(static|abstract|sealed|partial)\s+)*(class|struct|interface|enum|record)\s+([A-Z]\w*)(?:<[^>{]*>)?\s*(?::\s*([^{]+?))?\s*(?:where\b[^{]*)?\{/g;
  for (let m; (m = declRe.exec(code));) {
    types.push({ name: m[3], kind: m[2], isStatic: /\bstatic\s+class\b/.test(m[0]) });
    if (m[4]) for (const b of m[4].split(',')) {
      const n = b.trim().replace(/<.*$/, '');
      if (/^[A-Z]\w*$/.test(n)) bases.push(n);
    }
  }
  const methods = [...code.matchAll(/\b(?:public|private|protected|internal)?\s*(?:static\s+|override\s+|virtual\s+|async\s+)*(?:[\w<>\[\],.?]+)\s+([A-Z]\w*)\s*\([^;{]*\)\s*(?:where[^{]*)?(?:\{|=>)/g)]
    .map(m => m[1]).filter(n => !['if', 'for', 'foreach', 'while', 'switch', 'using', 'return', 'new'].includes(n));
  if (types.some(t => t.kind === 'interface'))
    for (const m of code.matchAll(/\b[\w<>\[\],.?]+\s+([A-Z]\w*)\s*\([^;{)]*\)\s*;/g)) methods.push(m[1]);
  const lifecycle = UNITY_LIFECYCLE.filter(n => new RegExp(`\\bvoid\\s+${n}\\s*\\(`).test(code));
  const lines = raw.split('\n').length;

  // Señales que conviene mirar al revisar un flujo.
  const updateBody = (() => {
    const i = code.search(/\bvoid\s+(Update|LateUpdate|FixedUpdate)\s*\(/);
    if (i < 0) return '';
    let depth = 0, start = code.indexOf('{', i), j = start;
    for (; j < code.length; j++) { if (code[j] === '{') depth++; else if (code[j] === '}' && --depth === 0) break; }
    return code.slice(start, j);
  })();
  const count = re => (code.match(re) || []).length;
  const signals = {
    findObject: count(/\bFind(?:Objects?Of(?:Type)?|AnyObjectByType|FirstObjectByType|ObjectsByType|WithTag)\s*[<(]|GameObject\.Find\s*\(/g),
    getComponentInUpdate: (updateBody.match(/GetComponent(?:InChildren|InParent)?\s*</g) || []).length,
    coroutines: count(/\bStartCoroutine\s*\(/g),
    tweens: count(/\b(?:DOTween|DOVirtual)\.|\.DO[A-Z]\w*\s*\(/g),
    singleton: /\bpublic\s+static\s+\w+\s+(?:instance|Instance)\b/.test(code),
    staticEvents: count(/\bstatic\s+event\b/g) + count(/\bpublic\s+static\s+(?:System\.)?Action\b/g),
    sendMessage: count(/\b(?:SendMessage|BroadcastMessage)\s*\(/g),
    physicsQueries: count(/\bPhysics2D\.(?:Overlap|Raycast|BoxCast|CircleCast|CapsuleCast)\w*\s*\(/g),
  };
  return { file: rel, module, sub, lines, types, bases, methods: [...new Set(methods)], lifecycle, signals, code };
});

// Índice nombre de tipo -> archivo que lo declara.
const owner = new Map();
for (const r of recs) for (const t of r.types) if (!owner.has(t.name)) owner.set(t.name, r);

const edges = [];
for (const r of recs) {
  const own = new Set(r.types.map(t => t.name));
  const ids = r.code.match(/\b[A-Z]\w*\b/g) || [];
  const seen = new Map();
  for (const id of ids) {
    if (own.has(id) || !owner.has(id)) continue;
    const target = owner.get(id);
    if (target === r) continue;
    seen.set(id, (seen.get(id) || 0) + 1);
  }
  const byTarget = new Map();
  for (const [type, n] of seen) {
    const t = owner.get(type);
    const k = t.file;
    const e = byTarget.get(k) || { from: r.file, to: k, weight: 0, types: [], kinds: new Set() };
    e.weight += n;
    e.types.push(type);
    const esc = type.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
    if (r.bases.includes(type)) e.kinds.add(owner.get(type).types.find(x => x.name === type)?.kind === 'interface' ? 'implementa' : 'hereda');
    if (new RegExp(`\\b${esc}\\.(?:instance|Instance)\\b`).test(r.code)) e.kinds.add('singleton');
    if (new RegExp(`GetComponent(?:InChildren|InParent)?\\s*<\\s*${esc}\\s*>|TryGetComponent\\s*\\(\\s*out\\s+${esc}\\b|TryGetComponent\\s*<\\s*${esc}\\s*>`).test(r.code)) e.kinds.add('componente');
    if (t.types.find(x => x.name === type)?.isStatic) e.kinds.add('estático');
    if (t.types.find(x => x.name === type)?.kind === 'enum') e.kinds.add('enum');
    if (new RegExp(`\\[SerializeField\\][^;]*\\b${esc}\\b|public\\s+${esc}(?:\\[\\])?\\s+\\w+\\s*[;=]`).test(r.code)) e.kinds.add('referencia');
    byTarget.set(k, e);
  }
  for (const e of byTarget.values()) {
    if (!e.kinds.size) e.kinds.add('usa');
    edges.push({ ...e, kinds: [...e.kinds] });
  }
}

// Ciclos: componentes fuertemente conexas (Tarjan) entre archivos y entre módulos.
function scc(nodes, adj) {
  let idx = 0; const st = [], on = new Set(), index = new Map(), low = new Map(), out = [];
  const go = v => {
    index.set(v, idx); low.set(v, idx); idx++; st.push(v); on.add(v);
    for (const w of adj.get(v) || []) {
      if (!index.has(w)) { go(w); low.set(v, Math.min(low.get(v), low.get(w))); }
      else if (on.has(w)) low.set(v, Math.min(low.get(v), index.get(w)));
    }
    if (low.get(v) === index.get(v)) {
      const c = []; let w;
      do { w = st.pop(); on.delete(w); c.push(w); } while (w !== v);
      if (c.length > 1) out.push(c.sort());
    }
  };
  for (const v of nodes) if (!index.has(v)) go(v);
  return out;
}
const relevant = e => !e.kinds.every(k => k === 'enum');
const fileAdj = new Map();
for (const e of edges.filter(relevant)) fileAdj.set(e.from, [...(fileAdj.get(e.from) || []), e.to]);
const fileCycles = scc(recs.map(r => r.file), fileAdj);

const modOf = new Map(recs.map(r => [r.file, r.module]));
const modEdges = new Map();
for (const e of edges.filter(relevant)) {
  const a = modOf.get(e.from), b = modOf.get(e.to);
  if (a === b) continue;
  const k = a + '>' + b;
  modEdges.set(k, (modEdges.get(k) || 0) + 1);
}
const modules = [...new Set(recs.map(r => r.module))];
const modAdj = new Map();
for (const k of modEdges.keys()) { const [a, b] = k.split('>'); modAdj.set(a, [...(modAdj.get(a) || []), b]); }
const moduleCycles = scc(modules, modAdj);

// flows.json (curado a mano): se comprueba contra el código actual.
const flowsPath = path.join(here, 'flows.json');
const flows = fs.existsSync(flowsPath) ? JSON.parse(fs.readFileSync(flowsPath, 'utf8')) : [];
const byFile = new Map(recs.map(r => [r.file, r]));
for (const f of flows) for (const s of f.steps) {
  const r = byFile.get(s.file);
  s.broken = !r ? 'el archivo ya no existe' : s.method && !r.methods.includes(s.method) && !r.lifecycle.includes(s.method)
    ? `no se encontró el método ${s.method}` : undefined;
}

const out = {
  generated: new Date().toISOString(),
  commit: (() => { try { return fs.readFileSync(path.join(root, '.git', 'HEAD'), 'utf8').trim(); } catch { return ''; } })(),
  files: recs.map(({ code, bases, ...r }) => ({ ...r, types: r.types.map(t => t.name + (t.kind === 'class' ? '' : ' (' + t.kind + ')')) })),
  edges,
  moduleEdges: [...modEdges].map(([k, n]) => { const [from, to] = k.split('>'); return { from, to, count: n }; }),
  fileCycles,
  moduleCycles,
  flows,
};
// Resolver HEAD a hash corto si es una ref.
if (out.commit.startsWith('ref: ')) {
  try { out.commit = fs.readFileSync(path.join(root, '.git', out.commit.slice(5)), 'utf8').trim().slice(0, 7); } catch { out.commit = ''; }
} else out.commit = out.commit.slice(0, 7);

fs.writeFileSync(path.join(here, 'architecture.json'), JSON.stringify(out, null, 1));
const broken = flows.flatMap(f => f.steps.filter(s => s.broken).map(s => `${f.name}: ${s.file} ${s.method || ''} (${s.broken})`));
console.log(`${recs.length} archivos, ${edges.length} dependencias, ${fileCycles.length} ciclos entre archivos, ${moduleCycles.length} entre módulos.`);
if (broken.length) console.log('Pasos de flujo rotos:\n  ' + broken.join('\n  '));
