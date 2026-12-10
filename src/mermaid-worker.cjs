'use strict';
// mermaid-worker.cjs
// The parent assigns this process to a kill-on-close Windows job before sending stdin.
// This worker loads only locally installed Mermaid and Chromium; no CDN or document upload.
const fs = require('node:fs');
const path = require('node:path');
const { createRequire } = require('node:module');
const ORIGIN = 'http://mermaid-viewer.invalid';
const MAX_SOURCE = 50000;
const MAX_DIMENSION = 3500;
const MAX_PNG = 16 * 1024 * 1024;

async function readSource() {
    process.stdin.setEncoding('utf8');
    let input = '';
    for await (const part of process.stdin) {
        input += part;
        if (input.length > MAX_SOURCE * 6 + 1024) throw new Error('입력이 너무 큽니다.');
    }
    const source = JSON.parse(input);
    if (typeof source !== 'string' || !source.trim() || source.length > MAX_SOURCE) throw new Error('Mermaid 원문이 비어 있거나 너무 큽니다.');
    return source;
}

async function main() {
    const source = await readSource();
    const [runtimeArg, profileArg] = process.argv.slice(-2);
    const runtime = path.resolve(runtimeArg);
    const profile = path.resolve(profileArg);
    const localRequire = createRequire(path.join(runtime, 'package.json'));
    const puppeteer = localRequire('puppeteer');
    const dist = path.dirname(localRequire.resolve('mermaid'));
    if (!fs.existsSync(path.join(dist, 'mermaid.esm.min.mjs'))) throw new Error('Mermaid 모듈을 찾을 수 없습니다.');

    let browser;
    try {
        browser = await puppeteer.launch({
            headless: true,
            userDataDir: profile,
            args: ['--disable-background-networking', '--disable-sync', '--no-first-run', '--disable-default-apps', '--host-resolver-rules=MAP * ~NOTFOUND'],
            handleSIGINT: false, handleSIGTERM: false, handleSIGHUP: false,
            timeout: 20000
        });
        const page = await browser.newPage();
        await page.setViewport({width: 1200, height: 800, deviceScaleFactor: 1});
        await page.setRequestInterception(true);
        // Serve the static npm distribution through interception, not a server or a real hostname.
        // Abort *all* other requests (including local files, external image URLs and web fonts).
        page.on('request', async request => {
            try {
                const url = new URL(request.url());
                if (url.origin !== ORIGIN || request.method() !== 'GET') {
                    await request.abort(); return;
                }
                if (url.pathname === '/') {
                    await request.respond({
                        status: 200,
                        contentType: 'text/html; charset=utf-8',
                        headers: {
                            'Content-Security-Policy': "default-src 'none'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src data:; font-src 'self' data:; connect-src 'none'; object-src 'none'; frame-src 'none'; base-uri 'none'; form-action 'none'"
                        },
                        body: '<!doctype html><html><head><meta charset="utf-8"></head><body style="margin:0;background:white"><div id="diagram" style="display:inline-block"></div></body></html>'
                    });
                    return;
                }
                const prefix = '/dist/';
                if (!url.pathname.startsWith(prefix)) { await request.abort(); return; }
                const relative = decodeURIComponent(url.pathname.slice(prefix.length));
                const filename = path.resolve(dist, relative);
                if (!filename.startsWith(dist + path.sep)) { await request.abort(); return; }
                const type = {'.js':'text/javascript', '.mjs':'text/javascript', '.css':'text/css', '.json':'application/json', '.wasm':'application/wasm'}[path.extname(filename)];
                if (!type || !fs.existsSync(filename)) { await request.abort(); return; }
                await request.respond({status: 200, contentType: type, body: await fs.promises.readFile(filename)});
            } catch {
                try { if (!request.isInterceptResolutionHandled()) await request.abort(); } catch { /* closing */ }
            }
        });
        await page.goto(ORIGIN + '/', {waitUntil:'domcontentloaded', timeout: 15000});
        await page.evaluate(async ({source, max}) => {
            const {default: mermaid} = await import('/dist/mermaid.esm.min.mjs');
            mermaid.initialize({
                startOnLoad: false, securityLevel: 'strict', theme: 'default',
                maxTextSize: 50000, maxEdges: 500,
                suppressErrorRendering: true, fontFamily: 'Segoe UI, Malgun Gothic, sans-serif',
                secure: ['secure','securityLevel','startOnLoad','maxTextSize','maxEdges','suppressErrorRendering','dompurifyConfig','themeCSS'],
                flowchart: {htmlLabels: false}
            });
            const {svg} = await mermaid.render('markdown-viewer-diagram', source);
            const container = document.getElementById('diagram');
            container.innerHTML = svg;
            const element = container.querySelector('svg');
            if (!element) throw new Error('다이어그램 결과가 없습니다.');
            const view = element.viewBox.baseVal;
            let width = view.width, height = view.height;
            if (!(width > 0 && height > 0)) {
                const box = element.getBoundingClientRect(); width = box.width; height = box.height;
            }
            if (!(Number.isFinite(width) && Number.isFinite(height) && width > 0 && height > 0)) throw new Error('다이어그램 크기가 올바르지 않습니다.');
            const scale = Math.min(1, max / width, max / height);
            width = Math.max(1, Math.ceil(width * scale));
            height = Math.max(1, Math.ceil(height * scale));
            element.setAttribute('width', String(width));
            element.setAttribute('height', String(height));
            element.style.cssText += ';display:block;max-width:none;width:' + width + 'px;height:' + height + 'px';
            container.style.width = width + 'px';
            container.style.height = height + 'px';
            container.style.overflow = 'hidden';
            await document.fonts.ready;
        }, {source, max: MAX_DIMENSION});
        const diagram = await page.$('#diagram');
        if (!diagram) throw new Error('다이어그램 결과가 없습니다.');
        const png = Buffer.from(await diagram.screenshot({type:'png'}));
        if (png.length === 0 || png.length > MAX_PNG) throw new Error('다이어그램 이미지가 너무 큽니다.');
        await diagram.dispose();
        return png.toString('base64');
    } finally {
        if (browser) await browser.close();
    }
}

main().then(png => process.stdout.write(png), err => {
    // Keep stdout reserved for the image and bound diagnostic size.
    process.stderr.write(String(err?.message ?? err).slice(0, 400));
    process.exitCode = 1;
});
