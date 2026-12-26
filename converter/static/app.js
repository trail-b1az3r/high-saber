"use strict";
// HighSaber converter page. Sends the file as the request body (no form encoding) and follows the job until its file is ready.

const $ = (s, el = document) => el.querySelector(s);
const form = $("#convert");
const fileInput = $("#file");
const go = $("#go");
const message = $("#message");
const bar = $("#upload");
const STORE = "highsaber-converter-jobs";
let info = null;
let chosen = null;
let busy = false;

const fmtBytes = n => n >= 1048576 ? (n / 1048576).toFixed(1) + " MB" : Math.max(1, Math.round(n / 1024)) + " KB";
const fmtTime = s => { s = Math.round(s); const m = Math.floor(s / 60); return m ? `${m} min ${s % 60} s` : `${s} s`; };
const clock = t => new Date(t * 1000).toLocaleTimeString([], { hour: "numeric", minute: "2-digit" });

function say(text, bad = false) { message.textContent = text; message.classList.toggle("bad", bad); }

function format() { return form.elements.format.value; }

function showOptions() {
  for (const el of document.querySelectorAll(".options")) el.hidden = el.dataset.for !== format();
  updateButton();
}

function updateButton() {
  const ok = info && info.formats[format()];
  go.disabled = busy || !chosen || !ok;
}

function fill(select, values, label, pick) {
  select.replaceChildren(...values.map(v => { const o = new Option(label(v), v); o.selected = v === pick; return o; }));
}

async function loadInfo() {
  try {
    const r = await fetch("/api/info");
    info = await r.json();
  } catch { say("The converter can't be reached right now.", true); return; }
  for (const el of document.querySelectorAll("[data-keep]")) el.textContent = info.keep_hours;
  fill(form.elements["ancl-bitrate"], info.ancl_bitrates, v => `${v} kbit/s`, 128);
  fill(form.elements["vmf1-bitrate"], info.ancl_bitrates, v => `${v} kbit/s`, 128);
  fill(form.elements["vmf1-height"], info.video_heights, v => `Up to ${v}p`, 720);
  for (const radio of form.elements.format) {
    const ok = info.formats[radio.value];
    radio.disabled = !ok;
    radio.closest(".format").querySelector(".state").textContent = ok ? "" : "Not available yet";
  }
  if (!info.formats[format()]) {
    const first = [...form.elements.format].find(r => !r.disabled);
    if (first) first.checked = true;
  }
  $("#limits").textContent = `Up to ${info.max_mb} MB: audio up to ${info.audio_minutes} minutes, video up to ${info.video_minutes} minutes`;
  showOptions();
}

function choose(file) {
  chosen = file || null;
  $("#file-name").textContent = chosen ? `${chosen.name} (${fmtBytes(chosen.size)})` : "Choose a file or drop it here";
  say("");
  if (chosen && info && chosen.size > info.max_mb * 1048576) {
    say(`This file is ${fmtBytes(chosen.size)}. Files can be up to ${info.max_mb} MB.`, true);
    chosen = null;
  }
  updateButton();
}

function query() {
  const f = format(), e = form.elements, q = new URLSearchParams({ format: f, name: chosen.name });
  if (f === "ancl") q.set("bitrate", e["ancl-bitrate"].value);
  if (f === "anne") q.set("level", e["anne-level"].value);
  if (f === "vmf1") { q.set("height", e["vmf1-height"].value); q.set("crf", e["vmf1-crf"].value); q.set("bitrate", e["vmf1-bitrate"].value); }
  return q;
}

function send() {
  return new Promise((resolve, reject) => {
    const x = new XMLHttpRequest();
    x.open("POST", "/api/jobs?" + query());
    x.setRequestHeader("Content-Type", "application/octet-stream");
    x.upload.onprogress = e => { if (e.lengthComputable) { bar.max = e.total; bar.value = e.loaded; } };
    x.upload.onload = () => say("Checking the file…");
    x.onload = () => {
      let body = {};
      try { body = JSON.parse(x.responseText); } catch {}
      if (x.status >= 200 && x.status < 300) resolve(body);
      else reject(new Error(body.error || (typeof body.detail === "string" ? body.detail : "") || `The converter said no (${x.status}).`));
    };
    x.onerror = () => reject(new Error("The upload stopped. Check your connection and try again."));
    x.send(chosen);
  });
}

form.addEventListener("submit", async e => {
  e.preventDefault();
  if (go.disabled) return;
  busy = true; updateButton();
  bar.hidden = false; bar.value = 0;
  say("Sending…");
  try {
    const job = await send();
    remember(job.id);
    say("");
    choose(null);
    fileInput.value = "";
    history.replaceState(null, "", "/job/" + job.id);
    render(job);
    follow(job.id);
  } catch (err) { say(err.message, true); }
  bar.hidden = true;
  busy = false; updateButton();
});

// ---- jobs this browser started --------------------------------------------------------------------------------
function remembered() { try { return JSON.parse(localStorage.getItem(STORE)) || []; } catch { return []; } }
function remember(id) { localStorage.setItem(STORE, JSON.stringify([id, ...remembered().filter(x => x !== id)].slice(0, 10))); }
function forget(id) { localStorage.setItem(STORE, JSON.stringify(remembered().filter(x => x !== id))); }

function row(id) {
  let li = document.getElementById("job-" + id);
  if (!li) {
    li = document.createElement("li");
    li.className = "job"; li.id = "job-" + id;
    li.innerHTML = `<div><div class="title"></div><div class="info"></div></div><div class="actions"></div>`;
    $("#job-list").prepend(li);
  }
  $("#jobs").hidden = false;
  return li;
}

function render(job) {
  const li = row(job.id);
  $(".title", li).textContent = job.name;
  const inf = $(".info", li), actions = $(".actions", li);
  inf.className = "info";
  actions.replaceChildren();
  const fmt = job.format.toUpperCase();
  if (job.state === "waiting") {
    inf.textContent = job.position > 1 ? `Waiting to be converted to ${fmt}, ${job.position - 1} ahead of it` : `Next to be converted to ${fmt}`;
  } else if (job.state === "converting") {
    inf.textContent = `Converting to ${fmt}, ${fmtTime(Date.now() / 1000 - job.started)} so far`;
  } else if (job.state === "done") {
    inf.classList.add("good");
    inf.textContent = `${fmt}, ${fmtBytes(job.size_out)} (from ${fmtBytes(job.size_in)}), made in ${fmtTime(job.finished - job.started)}. Deleted at ${clock(job.expires)}.`;
    const a = document.createElement("a");
    a.className = "button primary"; a.href = `/api/jobs/${job.id}/download`; a.textContent = "Download";
    actions.append(a);
  } else {
    inf.classList.add("bad");
    inf.textContent = job.error || "The conversion failed.";
  }
  if (job.state !== "converting") {
    const del = document.createElement("button");
    del.type = "button"; del.textContent = job.state === "waiting" ? "Cancel" : "Delete";
    del.onclick = async () => {
      const r = await fetch(`/api/jobs/${job.id}`, { method: "DELETE" });
      if (r.ok || r.status === 404) { forget(job.id); li.remove(); if (!$("#job-list").children.length) $("#jobs").hidden = true; }
    };
    actions.append(del);
  }
}

async function follow(id) {
  for (;;) {
    let r;
    try { r = await fetch(`/api/jobs/${id}`); } catch { await new Promise(t => setTimeout(t, 5000)); continue; }
    if (r.status === 404) { forget(id); document.getElementById("job-" + id)?.remove(); return; }
    const job = await r.json();
    render(job);
    if (job.state === "done" || job.state === "failed") return;
    await new Promise(t => setTimeout(t, job.state === "converting" ? 2000 : 4000));
  }
}

// ---- wiring -----------------------------------------------------------------------------------------------------
for (const radio of form.elements.format) radio.addEventListener("change", showOptions);
fileInput.addEventListener("change", () => choose(fileInput.files[0]));
const drop = $("#drop");
for (const t of ["dragenter", "dragover"]) drop.addEventListener(t, e => { e.preventDefault(); drop.classList.add("over"); });
for (const t of ["dragleave", "drop"]) drop.addEventListener(t, () => drop.classList.remove("over"));
drop.addEventListener("drop", e => { e.preventDefault(); if (e.dataTransfer.files[0]) choose(e.dataTransfer.files[0]); });

loadInfo();
const fromPath = location.pathname.match(/^\/job\/([\w-]+)$/);
if (fromPath) remember(fromPath[1]);
for (const id of remembered().reverse()) follow(id);
