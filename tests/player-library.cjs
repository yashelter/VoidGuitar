const { chromium } = require('playwright-core');
const { spawn } = require('node:child_process');
const { once } = require('node:events');
const path = require('node:path');
const fs = require('node:fs');
const os = require('node:os');
const assert = require('node:assert/strict');

(async () => {
    const dir = path.resolve(process.argv[2]);
    assert.ok(fs.existsSync(path.join(dir,'VoidGuitar.Web.dll')));
    const data = fs.mkdtempSync(path.join(os.tmpdir(),'vg-player-test-'));
    if (process.env.VG_ELECTRIC_BANK) {
        fs.copyFileSync(process.env.VG_ELECTRIC_BANK,path.join(data,'electric-live.sf2'));
    }
    const port = 15188;
    const browser = await chromium.launch({channel:process.env.VG_BROWSER || 'chrome'});
    const page = await browser.newPage({viewport:{width:1366,height:768}});
    page.setDefaultTimeout(7500);
    const errors = [];
    page.on('pageerror', e => errors.push(e.message));
    page.on('console', m => { if (m.type() === 'error') console.error(m.text().slice(0,200)); });
    await page.route('**/*', route => new URL(route.request().url()).hostname === 'localhost'
        ? route.continue() : route.abort());
    let host;
    async function start() {
        host = spawn('dotnet',['VoidGuitar.Web.dll','--headless'],{
            cwd:dir, windowsHide:true, env:{...process.env,VoidGuitar__DataDirectory:data,VoidGuitar__Port:String(port)}
        });
        host.stderr.pipe(process.stderr);
        await new Promise((resolve,reject) => {
            host.once('exit',code => reject(new Error('Host exited '+code)));
            host.stdout.on('data',chunk => {
                if (chunk.includes('Now listening')) resolve();
                if (chunk.includes('fail:')) console.error(chunk.toString().slice(0,400));
            });
        });
        await page.goto('http://localhost:'+port);
    }
    async function stop() {
        await page.goto('about:blank');
        if (host?.exitCode === null && !host.killed) {
            const exit = once(host,'exit');
            host.kill();
            await exit;
        }
    }
    const ui = id => page.locator('[data-id="'+id+'"]');
    const ready = () => page.waitForSelector('[data-id=play]:enabled');
    const preset = n => page.locator('[data-speed="'+n+'"]').click();
    try {
        await start();
        await page.locator('.vl-header [popovertarget="vl-studies"]').click();
        await page.locator('#vl-studies').getByText('Хроматика',{exact:true}).click();
        await ready();
        await page.locator('.vg-notice-close').click();
        for (const width of [1024,1280,1351,1551,1751,1920,1941,1366]) {
            await page.setViewportSize({width,height:768});
            for (const selector of ['.vp-nav .vl-header','.vg-desktop > header','.vp-transport']) {
                assert.ok(await page.locator(selector).evaluate(el=>el.scrollWidth <= el.clientWidth),selector+' at '+width);
            }
        }
        if (process.env.VG_SCREENSHOT) await page.screenshot({path:process.env.VG_SCREENSHOT});
        await page.locator('.vp-settings').click();
        const settings = page.locator('#vp-settings');
        await settings.getByText('Звук и калибровка',{exact:true}).waitFor();
        if (process.env.VG_SCREENSHOT) await page.screenshot({path:process.env.VG_SCREENSHOT+'.settings.png'});
        for (const name of ['Профиль','Данные','Обновления','Звук']) {
            await settings.getByRole('tab',{name,exact:true}).click();
            await settings.locator('.vg-settings-tabs .is-active').filter({hasText:name}).waitFor();
        }
        await settings.getByLabel('Закрыть настройки').click();
        await settings.waitFor({state:'hidden'});
        await settings.locator('.vg-settings-page').waitFor({state:'detached'});
        await page.locator('.vp-settings').click();
        await settings.getByText('Звук и калибровка',{exact:true}).waitFor();
        await page.keyboard.press('Escape');
        await settings.waitFor({state:'hidden'});
        await ui('volume').fill('64');
        await ui('mute').click();
        assert.equal(await ui('volume').inputValue(),'0');
        await ui('mute').click();
        assert.equal(await ui('volume').inputValue(),'64');
        await ui('seek').fill('4000');
        await ui('bar').filter({hasText:'Такт 2'}).waitFor();
        await ui('seek').fill('0');
        await ui('bounds').click();
        await ui('start').fill('2');
        await ui('end').fill('3');
        await ui('rangeEditor').getByText('Повторять').click();
        assert.equal(await ui('loopInfo').innerText(),'Такты 2–3');
        assert.equal(await ui('loop').getAttribute('aria-pressed'),'true');
        await ui('seek').fill('5000');
        await preset(75);
        const playerTempo = parseFloat((await ui('bpm').innerText()).replace(',','.'));
        const trainer = page.frameLocator('iframe[title="Тренажёр ритма"]');
        await ui('practiceRhythm').click();
        await trainer.locator('#pages button').nth(1).waitFor();
        assert.equal(await trainer.locator('#bar').inputValue(),'2');
        assert.equal(await trainer.locator('#endBar').inputValue(),'3');
        assert.equal(Number(await trainer.locator('#speed').inputValue()),playerTempo);
        const activeBar = trainer.locator('#bar-marker');
        await activeBar.waitFor();
        const firstBar = await activeBar.boundingBox();
        const lanes = trainer.locator('.lane');
        assert.equal(await lanes.count(),2);
        const arrow = lanes.last().locator('.mark').first();
        await arrow.click();
        const arrowBox = await arrow.boundingBox();
        const beatBox = await trainer.locator('#beat-marker').boundingBox();
        assert.ok(Math.abs(arrowBox.x+arrowBox.width/2-beatBox.x-beatBox.width/2)<1);
        assert.ok(arrowBox.y>beatBox.y+beatBox.height);
        const secondBar = await activeBar.boundingBox();
        assert.ok(secondBar.x >= firstBar.x + firstBar.width - 1);
        assert.equal(secondBar.y,firstBar.y);
        assert.equal(await trainer.locator('#viewport').evaluate(el=>el.scrollTop),0);
        await page.mouse.click(firstBar.x+firstBar.width*.65,firstBar.y+firstBar.height*.5);
        await trainer.locator('#pages [aria-current=true]').filter({hasText:'Такт 2'}).waitFor();
        await trainer.locator('#beat-marker').waitFor();
        await trainer.locator('#pages button').last().click();
        await trainer.locator('#focus').click();
        assert.equal(await trainer.locator('#bar').inputValue(),'3');
        await trainer.locator('#restore').click();
        assert.equal(await trainer.locator('#bar').inputValue(),'2');
        await trainer.locator('#repeat').selectOption('1');
        await trainer.locator('#presets button').last().click();
        await trainer.locator('#start').click();
        await trainer.locator('#pages [aria-current=true]').filter({hasText:'Такт 3'}).waitFor();
        await trainer.locator('#phase').filter({hasText:'Твоя очередь'}).waitFor();
        await trainer.locator('#review button').first().waitFor();
        assert.equal(await trainer.locator('#pages .missed').count(),2);
        assert.equal(await trainer.locator('.lane:has(.dot[title="Пропуск"])').count(),2);
        await trainer.locator('#pages button').first().click();
        await trainer.locator('.dot[title="Пропуск"]').first().waitFor();
        await trainer.locator('#demo').uncheck();
        await trainer.locator('#guide').uncheck();
        await page.getByRole('tab',{name:'Плеер'}).click();
        await ready();
        await page.getByRole('tab',{name:'Библиотека'}).click();
        await page.locator('.vl-track').first().waitFor();
        await page.getByRole('tab',{name:'Плеер'}).click();
        await ready();
        assert.equal(await ui('loopInfo').innerText(),'Такты 2–3');
        await page.waitForFunction(()=>Math.abs(document.querySelector('[data-id=seek]').value-5000)<10);
        await ui('full').click();
        await page.locator('.vp-nav').waitFor({state:'hidden'});
        await ui('full').click();
        await page.locator('.vp-nav').waitFor();
        await ui('bounds').click();
        await ui('end').fill('1');
        await ui('rangeEditor').getByText('Повторять').click();
        assert.ok(await ui('rangeEditor').isVisible());
        await ui('cancelRange').click();
        assert.equal(await ui('loopInfo').innerText(),'Такты 2–3');
        await ui('loop').click();
        await ui('bpm').click();
        await ui('tempo').fill('71');
        await ui('tempo').press('Enter');
        assert.equal(await ui('bpm').innerText(),'71 уд/мин');
        await ui('slider').dblclick();
        assert.equal(await ui('speed').inputValue(),'100');
        await ui('tools').click();
        await ui('auto').click();
        await ui('clean').click();
        await ui('click').click();
        assert.equal(await ui('click').getAttribute('aria-pressed'),'true');
        await ui('click').click();
        assert.equal(await ui('clean').innerText(),'Чисто · 1/3');
        await ui('auto').click();
        await ui('tools').click();
        await preset(50);
        await ui('loop').click();
        await ui('tuning').click();
        await ui('mixPanel').locator('select:has(option[value="drop-d"])').selectOption('drop-d');
        await page.getByText('Применить строй').click();
        await page.getByText('D A D G B E',{exact:true}).waitFor();
        await page.locator('[data-pane=sound]').click();
        await ui('sound').locator('select:has(option[value="rhythm"])').selectOption('rhythm');
        const drive = ui('sound').getByRole('slider',{name:'Перегруз'});
        await drive.fill('1');
        assert.equal(await drive.getAttribute('aria-valuetext'),'Средний');
        await ui('sound').getByText('Тёплый',{exact:true}).click();
        if (process.env.VG_ELECTRIC_BANK) {
            await ui('sound').locator('select:has(option[value="electric"])').selectOption('electric');
            await ui('status').filter({hasText:'усилитель 4×12'}).waitFor({timeout:30000});
            await ui('sound').locator('select:has(option[value="live"])').waitFor();
            await page.waitForTimeout(500);
            const surface = await page.locator('.at-surface svg').first().elementHandle();
            const mixer = await drive.elementHandle();
            for (const playing of [false,true]) {
                if (playing) await ui('play').click();
                for (const enabled of [true,false]) {
                    await ui('click').click();
                    await page.waitForTimeout(350);
                    assert.equal(await ui('click').getAttribute('aria-pressed'),String(enabled));
                    assert.ok(await surface.evaluate(el=>el.isConnected),'Metronome replaced the tablature');
                    assert.ok(await mixer.evaluate(el=>el.isConnected),'Metronome replaced the mixer');
                    assert.equal(await ui('play').innerText(),playing?'Пауза':'Играть');
                    assert.equal(await ui('loop').getAttribute('aria-pressed'),'true');
                }
                if (playing) await ui('play').click();
            }
        }
        if (process.env.VG_SCREENSHOT) await page.screenshot({path:process.env.VG_SCREENSHOT+'.mix.png'});
        await page.locator('[data-pane=view]').click();
        for (const id of ['rhythm','follow']) {
            await ui(id).click();
            assert.equal(await ui(id).getAttribute('aria-pressed'),'false');
            await ui(id).click();
        }
        await page.locator('[data-pane=sound]').click();
        assert.equal(await ui('track').locator('option').count(),1);
        assert.equal(await page.getByText('Играть без моей партии').isHidden(),true);
        await page.getByLabel('Версии и источник').click();
        await page.locator('input[type=file]').first().setInputFiles(path.resolve(__dirname,
            '../src/VoidGuitar.UI/wwwroot/samples/am-c-g-em-etude.musicxml'));
        await page.getByText(/прикреплена к песне/).waitFor();
        await ready();
        assert.equal(await ui('speed').inputValue(),'100');
        await preset(75);
        await page.getByRole('tab',{name:'Библиотека'}).click();
        await page.locator('.vl-track').first().waitFor();
        await page.locator('.vl-resume').filter({hasText:'75%'}).waitFor();
        await page.locator('.vl-resume .vl-primary').click();
        await ready();
        assert.equal(await ui('speed').inputValue(),'75');
        await page.getByRole('tab',{name:'Библиотека'}).click();
        const title = page.locator('.vl-name').filter({hasText:'Хроматика'});
        const cover = await title.locator('..').locator('img').getAttribute('src');
        await page.locator('.vl-header [popovertarget="vl-studies"]').click();
        await page.locator('#vl-studies button').first().click();
        await ready();
        await page.getByRole('tab',{name:'Библиотека'}).click();
        await page.locator('.vl-track').nth(1).waitFor();
        await page.locator('.vl-carousel button').last().click();
        await page.locator('.vl-hero h2').filter({hasText:'Хроматика'}).waitFor();
        await page.locator('[popovertarget="vl-filters"]').first().click();
        await page.locator('#vl-filters select').first().selectOption('Гитара');
        await page.locator('#vl-filters .vl-primary').click();
        await page.locator('.vl-selected').waitFor();
        await page.locator('.vl-brand').click();
        await page.locator('.vl-hero').waitFor();
        await page.locator('.vl-header [aria-label="Настройки"]').click();
        await page.locator('#vp-settings .vg-settings-page').waitFor();
        await page.keyboard.press('Escape');
        await page.locator('#vp-settings').waitFor({state:'hidden'});
        assert.equal(new Set(await page.locator('.vl-art img').evaluateAll(imgs=>imgs.map(img=>img.src))).size,2);
        await page.locator('.vl-order select').selectOption('Title');
        await page.locator('.vl-search input').fill('Хроматика');
        await page.locator('.vl-track').nth(1).waitFor({state:'detached'});
        assert.equal(await title.locator('..').locator('img').getAttribute('src'),cover);
        if (process.env.VG_SCREENSHOT) await page.screenshot({path:process.env.VG_SCREENSHOT+'.library.png'});
        await title.click();
        await ready();
        const tab = name => page.getByRole('tab',{name});
        assert.equal(await tab('Плеер').getAttribute('aria-selected'),'true');
        await preset(75);
        await tab('Songsterr').click();
        await page.locator('.vs-search').waitFor();
        await tab('Плеер').click();
        await ready();
        assert.equal(await ui('speed').inputValue(),'75');
        await tab('Библиотека').click();
        assert.equal(await page.locator('.vl-search input').inputValue(),'Хроматика');
        await page.locator('.vl-search input').fill('');
        await page.locator('.vl-track').nth(1).waitFor();
        const row = page.locator('.vl-track').filter({has:title});
        await row.locator('[title="Тренировать ритм"]').click();
        await trainer.locator('#name').filter({hasText:'Хроматика'}).waitFor();
        assert.equal(await trainer.locator('#repeat').inputValue(),'1');
        assert.equal(await trainer.locator('#demo').isChecked(),false);
        assert.equal(await trainer.locator('#guide').isChecked(),false);
        await tab('Библиотека').click();
        await row.locator('[title="Действия с песней"]').click();
        await page.locator('#vl-info').getByText('Изменить песню').click();
        await page.locator('.vg-songs-dialog').waitFor();
        await page.locator('.vg-songs-dialog .vg-close-btn').click();
        for (const width of [1920,1024,810,390]) {
            await page.setViewportSize({width,height:800});
            assert.ok(await page.locator('.vl').evaluate(el=>el.scrollWidth<=el.clientWidth),'Library overflow at '+width);
            if (width===390 && process.env.VG_SCREENSHOT) await page.screenshot({path:process.env.VG_SCREENSHOT+'.small.png'});
        }
        await page.setViewportSize({width:1366,height:768});
        await stop();
        await start();
        await page.locator('.vl-resume').filter({hasText:'Продолжить'}).waitFor();
        assert.equal(await title.locator('..').locator('img').getAttribute('src'),cover);
        for (const [file,speed] of [['chromatic',50],['am-c-g',75]]) {
            await row.locator('.vl-versions').click();
            await page.locator('.vg-version-button').filter({hasText:file}).click();
            await ready();
            assert.equal(await ui('speed').inputValue(),String(speed));
            assert.equal(await ui('loop').getAttribute('aria-pressed'),String(speed === 50));
            if (speed === 50) {
                assert.equal(await ui('tuning').innerText(),'D A D G B E');
                assert.equal(await ui('volume').inputValue(),'64');
            }
            await page.getByRole('tab',{name:'Библиотека'}).click();
        }
        await page.locator('.vl-rhythm').click();
        const rhythm = page.frameLocator('iframe[title="Тренажёр ритма"]');
        await rhythm.locator('#version option').first().waitFor({state:'attached'});
        await rhythm.locator('#song').click();
        await rhythm.locator('#notation svg').first().waitFor({state:'attached'});
        assert.ok(await rhythm.locator('#version option').count() >= 3);
        assert.ok(await rhythm.locator('.mark').count() > 0);
        await rhythm.locator('.mark').first().click();
        await rhythm.locator('#beat-marker').waitFor();
        assert.match(await rhythm.locator('#explain').innerText(),/Один пробел/);
        assert.equal(await rhythm.locator('#repeat option').count(),32);
        await rhythm.locator('#repeat').selectOption('1');
        await rhythm.locator('#presets button').last().click();
        await rhythm.locator('#start').click();
        await rhythm.locator('#phase').filter({hasText:'Твоя очередь'}).waitFor();
        await page.keyboard.press('Space');
        await rhythm.locator('#review button').first().waitFor();
        assert.equal(await rhythm.locator('#review button').count(),1);
        assert.deepEqual(errors,[]);
        console.log('Offline restart and version independence passed');
    } catch (error) {
        console.error((await page.locator('body').innerText()).slice(0,700));
        throw error;
    } finally {
        await stop();
        await browser.close();
    }
})().catch(error => { console.error(error); process.exitCode = 1; });
