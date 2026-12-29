import test from 'node:test';
import assert from 'node:assert/strict';
import { bpm, percent, practiceSpeed, locate, rangeFor, playableRange, resumeTick } from '../src/VoidGuitar.UI/wwwroot/js/player-tempo.mjs';

test('empty loops and saved rests use the next playable bar in playback order', () => {
    const bars = [0,1,2,3,4,0].map((index, i) => ({
        masterBar:{ index }, start:i*100, end:(i+1)*100
    }));
    const audible = i => i !== 2 && i !== 3;
    assert.equal(playableRange(bars, rangeFor(bars, 2, 3), audible), false);
    assert.equal(playableRange(bars, rangeFor(bars, 2, 4), audible), true);
    assert.equal(resumeTick(bars, 230, null, audible), 400);
    assert.equal(resumeTick(bars, 230, rangeFor(bars, 1, 3), audible), 100);
    assert.equal(resumeTick(bars, 510, null, audible), 510);
    assert.equal(resumeTick(bars, 600, null, audible), 0);
});

test('speed is integral, bounded and scales every tempo', () => {
    assert.deepEqual([-10,25,48.9,100,151].map(percent), [25,25,49,100,150]);
    assert.deepEqual([120,90].map(t => bpm(t,50)), [60,45]);
    assert.equal(bpm(123,51),62.73);
});

test('practice steps round to the nearest percent and respect limits', () => {
    assert.equal(practiceSpeed(120,50,5,100),54);
    assert.equal(practiceSpeed(90,99,5,100),100);
    assert.equal(practiceSpeed(90,110,5,100),110);
    assert.equal(practiceSpeed(120,26,-5,100),25);
});

test('loops include the last bar and follow playback order through repeats', () => {
    const bars = [0,1,0,1,2].map((index,i) => ({masterBar:{index},start:960*i,end:960*(i+1)}));
    assert.deepEqual(rangeFor(bars,0,1),{startTick:0,endTick:1919});
    assert.deepEqual(rangeFor(bars,1,2),{startTick:960,endTick:4799});
    assert.equal(locate(bars,1920),bars[2]);
    assert.equal(locate(bars,1919),bars[1]);
});
