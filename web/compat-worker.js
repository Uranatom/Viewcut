/* global createFFmpegCore */
// Read the original File in slices through WORKERFS. Only the current output
// occupies FFmpeg's memory filesystem. Bound it to leave room for decoding.
const outputLimit = 256 * 1024 * 1024;
const output = '/clip';
let core;

async function initialize(file) {
  try {
    importScripts('./ffmpeg-core.js');
    const wasmURL = new URL('./ffmpeg-core.wasm', self.location.href).href;
    core = await createFFmpegCore({
      mainScriptUrlOrBlob: self.location.href + '#' + btoa(JSON.stringify({wasmURL})),
    });
  } catch (error) {
    console.error(error);
    throw new Error('compatUnavailable');
  }
  core.FS.mkdir('/input');
  core.FS.mount(core.FS.filesystems.WORKERFS, {blobs:[{name:'source', data:file}]}, '/input');
}

function encoding({turns,mirror,speed}, muxer) {
  if (!Number.isFinite(speed) || speed < .1 || speed > 10) throw new Error('invalidRange');
  const filters = [[],['transpose=clock'],['hflip','vflip'],['transpose=cclock']][turns];
  if (mirror) filters.push('hflip');
  filters.push('pad=ceil(iw/2)*2:ceil(ih/2)*2','setpts=PTS/'+speed);
  if (speed < 1) filters.push('tpad=stop_mode=clone:stop_duration=2');
  const audio = [];
  while (speed < .5) { audio.push('atempo=0.5'); speed *= 2; }
  while (speed > 2) { audio.push('atempo=2'); speed /= 2; }
  audio.push('atempo='+speed,'apad=pad_dur=2');
  const codec = muxer === 'webm'
    ? ['-c:v','libvpx','-crf','10','-b:v','6M','-threads','1','-deadline','realtime','-c:a','libopus']
    : ['-c:v','libx264','-preset','veryfast','-crf','18','-c:a',({avi:'libmp3lame',mpegts:'ac3'})[muxer] || 'aac'];
  return ['-vf',filters.join(','),'-pix_fmt','yuv420p',...codec,'-af',audio.join(','),'-b:a','192k'];
}

function cut({clip, muxer, extension, mime, edits}) {
  if (edits) return render([
    '-ss',String(clip.start),'-t',String(clip.end-clip.start),'-i','/input/source',
    '-map','0:V:0','-map','0:a?','-map_chapters','-1',...encoding(edits,muxer),
    '-t',String((clip.end-clip.start)/edits.speed),
    ...(extension === 'm2ts' ? ['-mpegts_m2ts_mode','1'] : []),
  ],muxer,mime);
  return render([
    '-ss', String(clip.start), '-i', '/input/source', '-t', String(clip.end - clip.start),
    '-map', '0:V:0', '-map', '0:a?', '-map_chapters', '-1',
    '-c', 'copy', '-avoid_negative_ts', 'make_zero',
    ...(extension === 'm2ts' ? ['-mpegts_m2ts_mode', '1'] : []),
  ], muxer, mime, true);
}

function thumbnail() {
  return render(['-i','/input/source','-map','0:V:0','-frames:v','1','-an',
    '-vf','scale=256:144:force_original_aspect_ratio=decrease','-c:v','mjpeg','-q:v','3'],
    'image2pipe','image/jpeg');
}

function preview() {
  return render([
    '-i', '/input/source', '-map', '0:V:0', '-map', '0:a:0?', '-map_chapters', '-1',
    '-vf', "scale=w='min(1280,iw)':h='min(720,ih)':force_original_aspect_ratio=decrease:force_divisible_by=2",
    '-c:v', 'libx264', '-preset', 'ultrafast', '-pix_fmt', 'yuv420p', '-crf', '25',
    '-c:a', 'aac', '-b:a', '96k',
  ], 'mp4', 'video/mp4');
}

function render(args, muxer, mime, checkKeyframe = false) {
  try {
    const result = core.exec('-hide_banner', '-loglevel', 'error', ...args,
      '-fs', String(outputLimit), '-f', muxer, output);
    core.reset();
    const info = core.FS.analyzePath(output);
    if (info.exists && info.object.usedBytes >= outputLimit - 1024 * 1024) throw new Error('compatTooLarge');
    if (result || !info.exists || !info.object.usedBytes) throw new Error('compatFailed');
    if (checkKeyframe) {
      core.ffprobe('-v', 'error', '-select_streams', 'V:0',
        '-read_intervals', '%+#1', '-show_entries', 'packet=flags', '-of', 'csv=p=0',
        '-o', '/flags', output);
      if (!core.FS.analyzePath('/flags').exists ||
          !core.FS.readFile('/flags', {encoding:'utf8'}).trimStart().startsWith('K')) {
        throw new Error('noKeyframe');
      }
    }
    return new Blob([core.FS.readFile(output)], {type:mime});
  } finally {
    core.reset();
    for (const path of [output, '/flags']) if (core.FS.analyzePath(path).exists) core.FS.unlink(path);
  }
}

self.onmessage = async ({data}) => {
  try {
    if (data.file) { await initialize(data.file); self.postMessage({}); return; }
    self.postMessage({blob:data.thumbnail ? thumbnail() : data.clip ? cut(data) : preview()});
  } catch (error) {
    console.error(error);
    self.postMessage({error:['compatUnavailable','compatTooLarge','noKeyframe'].includes(error.message) ? error.message : 'compatFailed'});
  }
};
