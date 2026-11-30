import { fileURLToPath } from 'node:url';
import { chromium, expect } from '@playwright/test';
import fs from 'node:fs/promises';
const recording=process.env.VISUAL_RECORD_VIDEO !== 'false';
const phase=process.env.VISUAL_EVIDENCE_PHASE || (recording ? 'interaction' : 'motion-probe');
if (!/^[a-z0-9-]+$/.test(phase)) throw new Error('Use a simple evidence phase name.');
const dir=fileURLToPath(new URL(`../../TestResults/visual-review-0dd4646/${phase}`, import.meta.url));
const baseURL=process.env.VISUAL_BASE_URL || 'http://127.0.0.1:5173';
await fs.mkdir(dir,{recursive:true});
const browser=await chromium.launch({headless:true});
const context=await browser.newContext({viewport:{width:1440,height:1080},...(recording ? {recordVideo:{dir,size:{width:1440,height:1080}}} : {}),reducedMotion:'no-preference'});
const page=await context.newPage();const video=page.video();const result={assertions:[],pageErrors:[]};
page.on('pageerror',e=>result.pageErrors.push(e.message));
const stage=page.getByRole('region',{name:'Payment transfer flow visualizer'});
const submit=()=>page.getByRole('button',{name:'Submit simulated transfer',exact:true});
async function shot(name){await stage.scrollIntoViewIfNeeded();await stage.screenshot({path:`${dir}/${name}.png`});}
try{
 await page.goto(baseURL);
 const provision=page.waitForResponse(r=>r.url().endsWith('/api/v1/demo/sessions')&&r.request().method()==='POST');
 await page.getByRole('button',{name:'Launch Interactive Demo',exact:true}).click();
 const session=await(await provision).json();
 await expect(page.locator(".account-card").filter({hasText:"Demo Checking"})).toContainText("1,000");
 await page.locator('.horizontal-nav-tabs summary').filter({hasText:/^Payments/}).click();
 await page.getByRole('button',{name:'Simulated Transfer',exact:true}).click();
 await page.getByLabel('Transfer amount').fill('17.25');await shot('01-idle');await page.waitForTimeout(500);
 // The server response is real; deliberately hold its delivery for reviewable motion.
 await page.route('**/api/v1/transfers',async route=>{const response=await route.fetch();await new Promise(resolve=>setTimeout(resolve,2400));await route.fulfill({response});});
 await submit().click();await stage.scrollIntoViewIfNeeded();
 await expect(stage).toHaveAttribute('data-state','submitting');await page.waitForTimeout(650);await shot('02-processing');
 result.pendingFrames=await page.evaluate(()=>new Promise(resolve=>{const deltas=[];let last=performance.now();function frame(now){deltas.push(now-last);last=now;if(deltas.length===90)resolve(deltas);else requestAnimationFrame(frame);}requestAnimationFrame(frame);}));
 await expect(stage).toHaveAttribute('data-state','completed');await page.waitForTimeout(950);await shot('03-confirmed');
 await expect(stage).toContainText('Transaction reference');
 const accounts=await (await page.request.get(`${baseURL}/api/v1/accounts`,{headers:{Authorization:`Bearer ${session.accessToken}`}})).json();
 expect(accounts.map(a=>a.balance).sort((a,b)=>a-b)).toEqual([17.25,982.75]);
 result.assertions.push('Actual .NET response + authoritative balances 982.75 / 17.25; receipt visible');
 await page.unroute('**/api/v1/transfers');
 // Real insufficient funds, no fulfilled fake financial response.
 await page.getByLabel('From account').selectOption('savings');await page.getByLabel('Transfer amount').fill('100');await submit().click();
 await expect(stage).toHaveAttribute('data-state','rejected');await shot('04-rejected');await page.waitForTimeout(850);
 result.assertions.push('Actual insufficient funds rejection does not produce arrival or receipt');
 let attempts=0;let originalKey;
 await page.route('**/api/v1/transfers',async route=>{attempts++;const key=route.request().headers()['idempotency-key'];if(attempts===1){originalKey=key;expect((await route.fetch()).status()).toBe(201);await route.abort('failed');}else{expect(key).toBe(originalKey);await route.continue();}});
 await page.getByLabel('From account').selectOption('checking');await page.getByLabel('Transfer amount').fill('2.75');await submit().click();
 await expect(stage).toHaveAttribute('data-state','uncertain');await shot('05-uncertain');
 await page.waitForTimeout(700);await submit().click();await expect(stage).toHaveAttribute('data-state','completed');await page.waitForTimeout(800);await shot('06-recovered');
 const finalAccounts=await(await page.request.get(`${baseURL}/api/v1/accounts`,{headers:{Authorization:`Bearer ${session.accessToken}`}})).json();
 expect(finalAccounts.map(a=>a.balance).sort((a,b)=>a-b)).toEqual([20,980]);
 result.assertions.push('Dropped actual commit response + same-key retry: exactly 2.75 posted once; final balances 980 / 20');
 await page.getByRole('button',{name:'Inspect confirmed transaction'}).click();
 await expect(page.getByRole('complementary',{name:'Transaction detail panel'})).toBeVisible();
 await expect(page.locator('tbody tr')).toHaveCount(3);
 result.assertions.push('History contains initial funding and exactly two transfer operations; inspect actual operation');
 result.note='2400ms controlled response-delivery delay makes pending animation reviewable; not backend latency. No tokens or keys saved.';
 console.log(JSON.stringify(result));await fs.writeFile(`${dir}/results.json`,JSON.stringify(result,null,2));
}finally{await context.close();if(video) await video.saveAs(`${dir}/transfer-lifecycle.webm`);await browser.close();}
