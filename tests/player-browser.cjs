const { chromium } = require('playwright-core');
const path = require('node:path');
const assert = require('node:assert/strict');
const http = require('node:http');
const fs = require('node:fs');

(async () => {
    const browser = await chromium.launch({channel:process.env.VG_BROWSER || 'chrome', args:['--autoplay-policy=no-user-gesture-required']});
    const root = path.resolve(__dirname,'../src/VoidGuitar.UI/wwwroot');
    const alpha = await import('../src/VoidGuitar.UI/wwwroot/lib/alphatab/alphaTab.core.min.mjs');
    let ensemble;
    let chord = false;
    const server = http.createServer((req,res) => {
        const file = path.resolve(root, req.url.replace('/_content/VoidGuitar.UI/',''));
        if (!file.startsWith(root+path.sep) || !fs.existsSync(file)) return res.writeHead(404).end();
        const type = {'.js':'text/javascript','.mjs':'text/javascript','.css':'text/css'}[path.extname(file)];
        res.writeHead(200,{'Content-Type':type || 'application/octet-stream'});
        if (file.endsWith('.musicxml')) {
            if (ensemble) return res.end(ensemble);
            if (chord) {
                return res.end(fs.readFileSync(file,'utf8').replace('</note>',
                    '</note><note><chord/><pitch><step>A</step><octave>2</octave></pitch><duration>2</duration><type>quarter</type><notations><technical><string>5</string><fret>0</fret></technical></notations></note>'));
            }
            return res.end(fs.readFileSync(file,'utf8').replaceAll('90','240')
                .replace('<measure number="2">','<measure number="2"><direction><direction-type><metronome><beat-unit>quarter</beat-unit><per-minute>180</per-minute></metronome></direction-type><sound tempo="180"/></direction>'));
        }
        fs.createReadStream(file).pipe(res);
    });
    await new Promise(resolve => server.listen(0,'127.0.0.1',resolve));
    try {
        const page = await browser.newPage({viewport:{width:1366,height:768}});
        page.setDefaultTimeout(7500);
        const errors = [];
        page.on('pageerror', e => { errors.push(e.message); console.error(e); });
        page.on('console', msg => { if (['error','warning'].includes(msg.type())) console.log(msg.text().slice(0,350)); });
        const address = 'http://127.0.0.1:'+server.address().port+'/';
        await page.route(address, route => route.fulfill({ contentType:'text/html', body:`
                <meta charset="utf-8"><div class="vg-desktop"></div>
                <script type="module">
                import { PitchDetector } from '/_content/VoidGuitar.UI/js/player-learning.js';
                import { mount } from '/_content/VoidGuitar.UI/js/player-desktop.js';
                const connect = AudioNode.prototype.connect;
                window.attacks = [];
                AudioNode.prototype.connect = function(target,...args) {
                    if (target === this.context.destination) {
                        const tap = this.context.createScriptProcessor(2048,1,1);
                        const detector = new PitchDetector(this.context.sampleRate,2048);
                        tap.onaudioprocess = event => {
                            const note = detector.detect(event.inputBuffer.getChannelData(0));
                            if (note.confidence > .9 && note.midi !== window.attacks.at(-1)) window.attacks.push(note.midi);
                        };
                        connect.call(this,tap);
                        connect.call(tap,target);
                    }
                    return connect.call(this,target,...args);
                };
                mount(document.querySelector('div'),'test',null,'/_content/VoidGuitar.UI/samples/chromatic-warmup-etude.musicxml');
                </script>` }));
        const item = id => page.locator('[data-id="'+id+'"]');
        const ready = () => page.waitForSelector('[data-id=play]:enabled');
        await page.goto(address);
        try {
            await ready();
            await page.waitForTimeout(500);
            const first = page.locator('.at-surface svg text').filter({hasText:/^2$/});
            const positions = await first.evaluateAll(els => els.map(el => el.getBoundingClientRect().toJSON()).filter(r => r.height > 11));
            const drag = positions.sort((a,b) => a.x-b.x);
            assert.ok(drag.length >= 2, JSON.stringify(positions));
            await page.mouse.move(drag[0].x+3,drag[0].y+4);
            await page.mouse.down();
            await page.mouse.move(drag[1].x+3,drag[1].y+4,{steps:10});
            await page.mouse.up();
            assert.equal(await item('loop').getAttribute('aria-pressed'),'true');
            assert.equal(await item('end').inputValue(),'2');
            await item('play').click();
            await page.waitForTimeout(650);
            for (const n of [50,25,100]) {
                await page.locator('[data-speed="'+n+'"]').click();
                await page.waitForTimeout(300);
                assert.equal(await item('speed').inputValue(),String(n));
                assert.equal(await item('loop').getAttribute('aria-pressed'),'true');
            }
            await page.keyboard.press('Space');
            await page.waitForTimeout(200);
            const state = () => page.evaluate(() => JSON.parse(localStorage['vg:player:test']));
            assert.ok((await state()).tick > 100);
            if ((await state()).bar === 1) await item('next').click();
            await page.waitForTimeout(200);
            await page.locator('[data-speed="50"]').click();
            assert.equal(await item('bpm').innerText(),'90 уд/мин');
            await item('full').click();
            await item('play').click();
            await item('play').filter({hasText:'Пауза'}).waitFor();
            for (const width of [1280,1920,3440]) {
                await page.setViewportSize({width,height:800});
                assert.ok(await item('play').isVisible());
                assert.ok(await item('loop').isVisible());
            }
            await page.evaluate(() => document.exitFullscreen());
            await item('play').click();
            await item('play').filter({hasText:'Играть'}).waitFor();
            console.log('before reload',await state());
            await page.reload();
            await ready();
            await page.waitForTimeout(500);
            console.log('restored',await state());
            assert.equal(await item('speed').inputValue(),'50');
            assert.equal(await item('loop').getAttribute('aria-pressed'),'true');
            assert.equal((await state()).bar,2);
            await item('tools').click();
            await item('auto').click();
            for (let i=0;i<3;i++) await item('clean').click();
            assert.equal(await item('speed').inputValue(),'53');
            await item('hard').click();
            assert.equal(await item('speed').inputValue(),'50');
            await item('mix').click();
            const bank = item('mixPanel').locator('select:has(option[value="studio"])');
            for (const id of ['original','studio']) {
                await bank.selectOption(id);
                await item('status').filter({hasText:id === 'original' ? 'sonivox' : 'Студийный банк'}).waitFor();
                await page.waitForTimeout(300);
                console.log(id, 'JS heap', await page.evaluate(() => performance.memory?.usedJSHeapSize));
            }
            await item('learn').click();
            await page.locator('.learning-route').getByText('Изменить').first().click();
            await page.getByLabel('Название').fill('Первая фраза');
            await page.getByText('Сохранить',{exact:true}).click();
            await page.getByText('Пересчитать маршрут').click();
            assert.match((await state()).phrase,/Первая фраза/);
            await page.getByText('Ожидание сыгранной ноты').click();
            await page.evaluate(() => navigator.mediaDevices.getUserMedia = async () => { throw new DOMException('Denied','NotAllowedError'); });
            await page.getByText('Включить ожидание').click();
            await page.getByText(/Доступ к микрофону запрещён/).waitFor();
            await item('back').click();
            await page.getByText('Виртуальный гриф').click();
            await page.locator('.learning-fret-active').first().waitFor();
            await page.evaluate(() => {
                const ctx = new AudioContext();
                const input = ctx.createMediaStreamDestination();
                const source = ctx.createOscillator();
                source.frequency.value = 110;
                const channels = ctx.createChannelMerger(2);
                source.connect(channels,0,0);
                channels.connect(input);
                source.start();
                window.source = source;
                navigator.mediaDevices.getUserMedia = async () => input.stream;
            });
            await page.getByText('Включить ожидание').click();
            await page.locator('.learning-status').filter({hasText:'Слышно Ля2'}).waitFor();
            await page.evaluate(() => window.source.frequency.value = 87.307);
            await page.locator('.learning-status').filter({hasText:'Сыграйте Фа♯2'}).waitFor();
            await item('learnPanel').getByText('Пропустить',{exact:true}).click();
            await page.locator('.learning-status').filter({hasText:'Сыграйте Соль2'}).waitFor();
            await page.evaluate(() => window.source.context.close());
            await item('learn').click();
            await item('speed').fill('67');
            await item('speed').press('Enter');
            await item('speed').blur();
            assert.equal(await item('slider').inputValue(),'67');
            for (const n of [25,50]) {
                await item('back').click();
                await page.locator('[data-speed="'+n+'"]').click();
                await page.evaluate(() => window.attacks.length = 0);
                await item('play').click();
                await page.waitForFunction(() => window.attacks.length >= 2);
                await item('play').click();
                assert.deepEqual(await page.evaluate(() => window.attacks.slice(0,2)),[41,42]);
                await page.waitForTimeout(300);
            }
            await page.locator('[data-speed="100"]').click();
            await item('back').click();
            await page.evaluate(() => {
                window.cycles = [];
                window.attacks.length = 0;
                let prev = '';
                const bar = document.querySelector('[data-id=bar]');
                new MutationObserver(() => {
                    if (bar.textContent !== prev) {
                        prev = bar.textContent;
                        window.cycles.push([prev,performance.now()]);
                    }
                }).observe(bar,{childList:true});
            });
            await item('play').click();
            await page.waitForFunction(() => window.cycles.length >= 21,null,{timeout:35000});
            await item('play').click();
            const cycles = await page.evaluate(() => window.cycles);
            const elapsed = cycles[20][1]-cycles[0][1];
            const attacks = await page.evaluate(() => window.attacks);
            console.log('Detected pitches', attacks.length);
            const expected = [41,42,43,44,46,47,48,49];
            assert.deepEqual(attacks.slice(0,80),Array(10).fill(expected).flat());
            console.log('10 loops (ms)', elapsed);
            assert.ok(Math.abs(elapsed - 23333) < 700,JSON.stringify(cycles));
            chord = true;
            await page.evaluate(() => localStorage.clear());
            await page.reload();
            await ready();
            await item('back').click();
            await item('learn').click();
            await page.getByText('Ожидание сыгранной ноты').click();
            await page.evaluate(() => {
                const ctx = new AudioContext();
                navigator.mediaDevices.getUserMedia = async () => ctx.createMediaStreamDestination().stream;
                navigator.mediaDevices.enumerateDevices = async () => [
                    {kind:'audioinput',label:'Scarlett 2i2 (test)',deviceId:'scarlett-test'}
                ];
            });
            await page.getByText('Включить ожидание').click();
            await page.getByText('Подтвердить аккорд').waitFor();
            await page.locator('select:has(option[value="scarlett-test"])').selectOption('scarlett-test');
            await page.getByText('Подтвердить аккорд').click();
            await page.locator('.learning-status').filter({hasText:'Сыграйте Фа♯2'}).waitFor();
            const load = () => alpha.importer.ScoreLoader.loadScoreFromBytes(
                fs.readFileSync(path.join(root,'samples/chromatic-warmup-etude.musicxml')));
            const score = load();
            const second = load().tracks[0];
            second.name = 'Аккомпанемент';
            second.playbackInfo.primaryChannel = 2;
            second.playbackInfo.secondaryChannel = 3;
            second.staves[0].stringTuning.tunings[5] = 38;
            score.addTrack(second);
            ensemble = new alpha.exporter.Gp7Exporter().export(score,new alpha.Settings());
            await page.goto('about:blank');
            await page.goto(address);
            await ready();
            await item('mix').click();
            const slider = item('mixPanel').locator('input[type=range]').first();
            const mute = item('mixPanel').locator('input[type=checkbox]').first();
            const solo = item('mixPanel').locator('input[type=checkbox]').nth(1);
            await item('track').selectOption('1');
            assert.equal(await item('tuning').innerText(),'D A D G B E');
            await slider.fill('0.45');
            await solo.check();
            await page.getByText('Играть без моей партии').click();
            assert.equal(await mute.isChecked(),true);
            assert.equal(await solo.isChecked(),false);
            await page.getByText('Вернуть микс').click();
            assert.equal(await mute.isChecked(),false);
            assert.equal(await solo.isChecked(),true);
            await item('track').selectOption('0');
            assert.equal(await item('tuning').innerText(),'E A D G B E');
            assert.equal(await solo.isChecked(),false);
            await item('track').selectOption('1');
            await page.reload();
            await ready();
            await item('mix').click();
            assert.equal(await item('track').inputValue(),'1');
            assert.equal(await slider.inputValue(),'0.45');
            assert.equal(await solo.isChecked(),true);
            assert.deepEqual(errors,[]);
        } finally {
            console.log(await item('status').innerText(),await item('bar').innerText(),await item('bpm').innerText());
            if (process.env.VG_SCREENSHOT) await page.screenshot({path:process.env.VG_SCREENSHOT});
        }
    } finally { await browser.close(); server.close(); }
})().catch(error => { console.error(error); process.exitCode = 1; });
