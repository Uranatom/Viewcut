import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { mkdir, writeFile } from 'node:fs/promises';
import path from 'node:path';
import { pathToFileURL } from 'node:url';
import { serve } from '../server.mjs';

const windows = process.platform === 'win32';
const tools = process.env.VIEWCUT_TEST_TOOLS || (windows ? '.tools/ffmpeg' : '');
const ffmpeg = tools ? path.resolve(tools, windows ? 'ffmpeg.exe' : 'ffmpeg') : 'ffmpeg';
const output = path.resolve('artifacts/web-formats');
await mkdir(output, {recursive:true});
const fixtures = [
  ['mp4','libx264','aac'], ['mov','libx264','aac'], ['m4v','libx264','aac'],
  ['MKV','libx264','aac'], ['webm','libvpx-vp9','libopus'], ['avi','mpeg4','libmp3lame'],
  ['ts','libx264','aac'], ['m2ts','libx264','ac3'],
];
function ff(args) { execFileSync(ffmpeg, ['-v','error', ...args], {windowsHide:true, timeout:30000}); }
for (const [ext, video, audio] of fixtures) {
  ff(['-y','-f','lavfi','-i','testsrc2=size=160x90:rate=24','-f','lavfi','-i','sine=frequency=440',
    '-t','3','-c:v',video,'-g','24','-c:a',audio,...(ext === 'm4v' ? ['-f','mp4'] : []),path.join(output,'sample.'+ext)]);
}

const { chromium, webkit } = await import(pathToFileURL(process.env.VIEWCUT_PLAYWRIGHT ||
  path.resolve('web/node_modules/playwright/index.mjs')).href);
const browsers = [
  ['Chrome',chromium,windows ? path.join(process.env.ProgramFiles,'Google/Chrome/Application/chrome.exe') : '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome'],
  ['Edge',chromium,windows ? path.join(process.env['ProgramFiles(x86)'],'Microsoft/Edge/Application/msedge.exe') : '/Applications/Microsoft Edge.app/Contents/MacOS/Microsoft Edge'],
  ...(!windows ? [['WebKit',webkit,undefined]] : []),
];
const host = process.env.VIEWCUT_FORMAT_TEST_URL ? null : await serve({port:0});
try {
  for (const [name, engine, executablePath] of browsers) {
    const browser = await engine.launch({headless:true, executablePath});
    try {
      const page = await browser.newPage();
      page.on('console', message => { if (message.type() === 'error') console.log(name, message.text()); });
      await page.addInitScript(() => {
        window.showDirectoryPicker = undefined;
        localStorage.clear();
        const createObjectURL = URL.createObjectURL.bind(URL);
        URL.createObjectURL = blob => {
          if (blob.type === 'application/zip') window.viewcutTestArchive = blob;
          return createObjectURL(blob);
        };
      });
      await page.goto(host?.url ?? process.env.VIEWCUT_FORMAT_TEST_URL);
      for (const adjusted of [false,true]) for (const [ext] of fixtures) {
        if (adjusted) await page.reload();
        const clip = 'sample_001.' + ext.toLowerCase();
        console.log(`Testing ${name}: ${ext}`);
        await page.locator('#fileInput').setInputFiles(path.join(output, 'sample.' + ext));
        try {
          await page.waitForFunction(filename => document.querySelector('#activeName').textContent === filename &&
            !document.querySelector('[data-action=markIn]').disabled && document.querySelector('#player').readyState >= 1,
            'sample.' + ext, {timeout:60000});
          for (const [time,action] of [[.6,'markIn'],[1.8,'markOut']]) {
            await page.locator('#player').evaluate((video, time) => { video.currentTime = time; }, time);
            await page.waitForFunction(time => { const video = document.querySelector('#player'); return video.readyState >= 2 && !video.seeking && Math.abs(video.currentTime - time) < .1; }, time);
            await page.locator(`[data-action=${action}]`).click();
          }
          if (adjusted) {
            const rate = page.locator('[data-action=speed]');
            for (const speed of [.1,10,1.25]) {
              await rate.click({button:'right'});
              await page.locator('#rateInput').fill(String(speed));
              await page.locator('#rateInput').press('Enter');
              assert.equal(await page.locator('#player').evaluate(v => v.playbackRate), speed);
            }
            await page.locator('[data-action=mirror]').click();
            await page.locator('[data-action=rotate]').click();
            await rate.hover();
            assert.equal(await page.locator('#rates button').count(),5);
            if (ext === 'mp4') {
              await page.evaluate(() => Promise.all(document.getAnimations().map(a => a.finished)));
              await page.screenshot({path:path.join(output,name+'-rates.png')});
            }
            const preset = page.locator('#rates button[value="2"]');
            const size = await preset.boundingBox();
            await preset.click({position:{x:size.width-4,y:size.height/2}});
            assert.equal(await page.locator('#player').evaluate(v => v.playbackRate),2);
            assert.equal(await rate.textContent(),'×2.0');
            if (ext === 'mov' || ext === 'm4v') {
              await rate.click({button:'right'});
              await page.locator('#rateInput').fill(ext === 'mov' ? '0.1' : '10');
              await page.locator('#rateInput').press('Enter');
            }
          }
          await page.locator('[data-action=export]').click();
          await page.locator('#downloadDialog[open]').waitFor({timeout:60000});
        } catch (error) {
          throw new Error(`${name} ${ext}: ${await page.locator('#status').textContent()}`, {cause:error});
        }
        const archive = Buffer.from(await page.evaluate(async () => {
          const blob = window.viewcutTestArchive;
          delete window.viewcutTestArchive;
          document.querySelector('#downloadDialog').close();
          const bytes = new Uint8Array(await blob.arrayBuffer());
          let binary = '';
          for (const byte of bytes) binary += String.fromCharCode(byte);
          return btoa(binary);
        }), 'base64');
        assert.equal(archive.readUInt32LE(0), 0x04034b50);
        const nameLength = archive.readUInt16LE(26), dataStart = 30 + nameLength + archive.readUInt16LE(28);
        assert.equal(archive.toString('utf8', 30, 30 + nameLength), clip);
        // The local ZIP64 extra field holds the stored entry size.
        const extra = 30 + nameLength;
        assert.equal(archive.readUInt16LE(extra), 1);
        const size = Number(archive.readBigUInt64LE(extra + 4));
        const exported = path.join(output, name + (adjusted ? '-edit-' : '-') + clip);
        await writeFile(exported, archive.subarray(dataStart, dataStart + size));
        ff(['-xerror','-i',exported,'-f','null','-']);
        if (adjusted) {
          const probe = execFileSync(ffmpeg.replace(/ffmpeg(\.exe)?$/, 'ffprobe$1'), ['-v','error','-of','json','-show_streams','-show_format',exported]);
          const {streams,format} = JSON.parse(probe);
          assert.equal(streams[0].width,90);
          assert.equal(streams[0].height,160);
          assert.equal(streams[1].codec_type,'audio');
          assert.ok(Math.abs(Number(format.duration)-(ext === 'mov' ? 12 : ext === 'm4v' ? .12 : .6))<.2,format.duration);
        }
        console.log(`PASS ${name}: ${ext} import, playback, cut and valid original-format export`);
      }
    } finally { await browser.close(); }
  }
} finally { host?.server.close(); }
