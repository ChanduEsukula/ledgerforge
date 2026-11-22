import { fileURLToPath } from 'node:url';
import { chromium } from '@playwright/test';
import fs from 'node:fs/promises';
const browser=await chromium.launch({headless:true});const result={environment:'Installed headless Chromium; 1440x900; local production previews; no network/CPU throttling; sequential warm-up then 3 fresh browser contexts per build. 12 in-document Home/FAQ navigation cycles, GC sampling. Desktop observations, not device or Lighthouse scores.',runs:[]};
for(const [label,baseURL] of [['baseline',process.env.BASELINE_URL || 'http://127.0.0.1:4174'],['current',process.env.CURRENT_URL || 'http://127.0.0.1:4173']]){
 for(let run=0;run<4;run++){
  const context=await browser.newContext({viewport:{width:1440,height:900},reducedMotion:'no-preference'});const page=await context.newPage();
  await page.addInitScript(()=>{window.__layoutShift=0;window.__longTasks=[];new PerformanceObserver(list=>{for(const e of list.getEntries())if(!e.hadRecentInput)window.__layoutShift+=e.value;}).observe({type:'layout-shift',buffered:true});new PerformanceObserver(list=>window.__longTasks.push(...list.getEntries().map(e=>e.duration))).observe({type:'longtask',buffered:true});});
  await page.goto(baseURL);await page.getByRole('heading',{name:'Move money. Explore reliability.'}).waitFor();await page.waitForTimeout(1700);
  const cdp=await context.newCDPSession(page);await cdp.send('HeapProfiler.collectGarbage');
  const initial=await cdp.send('Runtime.getHeapUsage');
  const homeFrames=await page.evaluate(()=>new Promise(resolve=>{const times=[];let last=performance.now();const frame=now=>{times.push(now-last);last=now;if(times.length===90)resolve(times);else requestAnimationFrame(frame)};requestAnimationFrame(frame)}));
  const observed=await page.evaluate(()=>({navigation:performance.getEntriesByType('navigation').map(e=>({domContentLoaded:e.domContentLoadedEventEnd,load:e.loadEventEnd})),js:performance.getEntriesByType('resource').filter(e=>new URL(e.name).pathname.endsWith('.js')).map(e=>({file:new URL(e.name).pathname.split('/').pop(),encodedBytes:e.encodedBodySize,decodedBytes:e.decodedBodySize})),layoutShift:window.__layoutShift,longTasks:window.__longTasks}));
  await page.getByRole('button',{name:'Read Engineering FAQ',exact:true}).click();await page.getByRole('heading',{name:'Frequently Asked Questions',exact:true}).waitFor();
  const start=performance.now();await page.getByRole('tab').last().click();const filterMs=performance.now()-start;
  const heapSamples=[];
  for(let i=0;i<12;i++){
   await page.getByRole('navigation',{name:'FAQ navigation'}).getByRole('button',{name:'Overview',exact:true}).click();await page.getByRole('heading',{name:'Move money. Explore reliability.'}).waitFor();await page.waitForTimeout(100);
   await page.getByRole('button',{name:'Read Engineering FAQ',exact:true}).click();await page.getByRole('heading',{name:'Frequently Asked Questions',exact:true}).waitFor();await page.waitForTimeout(150);
   if([0,2,5,11].includes(i)){await cdp.send('HeapProfiler.collectGarbage');heapSamples.push({cycle:i+1,heap:await cdp.send('Runtime.getHeapUsage'),dom:await cdp.send('Memory.getDOMCounters')});}
  }
  await cdp.send('HeapProfiler.collectGarbage');const final=await cdp.send('Runtime.getHeapUsage');
  if(run) result.runs.push({label,run,...observed,homeFrames,heapSamples,faqFilterWallTimeMs:filterMs,heapUsedAfterHome:initial.usedSize,heapUsedAfter12SpaNavigationCycles:final.usedSize});
  await context.close();
 }
}
await browser.close();await fs.writeFile(fileURLToPath(new URL('../../TestResults/visual-review-0dd4646/performance.json',import.meta.url)),JSON.stringify(result,null,2));console.log('Recorded six production browser samples.');
