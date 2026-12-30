import test from 'node:test'
import assert from 'node:assert/strict'
import { measure, timeline, nearest, gridPositions } from '../src/VoidGuitar.Web/wwwroot/rhythm-timing.mjs'

test('Grid pins attacks to engraved positions and interpolates empty subdivisions',()=>{
    assert.deepEqual(gridPositions([48,null,82,108,null,null],180),[48,65,82,108,132,156,180])
    assert.deepEqual(gridPositions([null,null,null,null],160),[20,55,90,125,160])
})

function bar(numerator,denominator,starts,tempo=120){
    return measure({
        masterBar:{timeSignatureNumerator:numerator,timeSignatureDenominator:denominator},
        voices:[{beats:starts.map(displayStart=>({displayStart,graceType:0,notes:[{}]}))}]
    },tempo,0)
}

test('A silent bar occupies its full duration between two playing bars',()=>{
    const silent=bar(4,4,[])
    const playing=bar(4,4,[0,480,960])
    assert.deepEqual(silent.hits,[])
    const plan=timeline([playing,silent,playing],60)
    assert.deepEqual(plan.pages.map(p=>p.start),[0,4,8])
    assert.equal(plan.duration,12)
})

test('Tempo changes and mixed meters preserve the selected speed ratio',()=>{
    const plan=timeline([bar(3,4,[0]),bar(6,8,[480],60),bar(4,4,[960])],90)
    assert.deepEqual(plan.pages.map(p=>p.tempo),[90,45,90])
    assert.deepEqual(plan.pages.map(p=>p.start),[0,2,6])
})

test('Triplets stay on their own grid and unsupported subdivisions are not rounded',()=>{
    const triplet=bar(4,4,[0,320,640])
    assert.equal(triplet.split,3)
    assert.deepEqual(triplet.hits,[0,1,2])
    assert.equal(bar(4,4,[0,137]).error,true)
})

test('Simultaneous attacks count once and tied continuations do not count',()=>{
    const note=(displayStart,isTieDestination=false)=>({displayStart,notes:[{isTieDestination}],graceType:0})
    const combined=measure({
        masterBar:{timeSignatureNumerator:4,timeSignatureDenominator:4},
        voices:[{beats:[note(0),note(960,true)]},{beats:[note(0),note(480)]}]
    },120,0)
    assert.deepEqual(combined.hits,[0,2])
})

test('A press at the bar boundary only matches the closest unplayed attack',()=>{
    const targets=[{t:1.9,window:.08},{t:2,window:.08}]
    assert.equal(nearest(targets,1.97),targets[1])
    targets[1].delta=-30
    assert.equal(nearest(targets,2.01),null)
    assert.equal(nearest(targets,1.86),targets[0])
})
