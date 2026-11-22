import { fileURLToPath } from 'node:url';
import { chromium } from '@playwright/test';
import fs from 'node:fs/promises';
const root=fileURLToPath(new URL('../../TestResults/visual-review-0dd4646', import.meta.url));
const baseURL=process.env.VISUAL_BASE_URL || 'http://127.0.0.1:5173';
const phase=process.argv[2] || 'review';
if (!/^[a-z0-9-]+$/.test(phase)) throw new Error('Use a simple evidence phase name.');
if (phase === 'before') throw new Error('The preserved baseline is immutable; choose a new review phase.');
await fs.mkdir(`${root}/${phase}`,{recursive:true});
const browser=await chromium.launch({headless:true});
const page=await browser.newPage({viewport:{width:1440,height:900},reducedMotion:'reduce'});
const issues=[]; page.on('pageerror',e=>issues.push({kind:'pageerror',message:e.message}));
page.on('console',m=>{if(m.type()==='error')issues.push({kind:'console',message:m.text().slice(0,300)})});
const widths=[[1920,1080],[1440,900],[1280,800],[1024,768],[768,1024],[390,844],[320,640]];
const measurements=[];
async function capture(name){
 for(const [width,height] of widths){
  await page.setViewportSize({width,height}); await page.waitForTimeout(150);
  const path=`${root}/${phase}/${name}-${width}.png`;
  try{await fs.access(path)}catch{await page.screenshot({path,fullPage:true})}
  measurements.push({page:name,width,height,...await page.evaluate(()=>({scrollWidth:document.documentElement.scrollWidth,viewport:innerWidth,heading:[...document.querySelectorAll('h1,h2')].map(e=>e.textContent).slice(0,7),canvas:document.querySelectorAll('canvas').length}))});
 }
 console.log(`Captured ${name} at seven sizes`);
 await page.setViewportSize({width:1440,height:900});
}
try {
 await page.goto(baseURL); await page.getByRole('heading',{name:'Move money. Explore reliability.'}).waitFor();
 await capture('home');
 await page.getByRole('button',{name:'Read Engineering FAQ',exact:true}).click(); await capture('faq');
 await page.goto(baseURL);
 await page.getByRole('button',{name:'Explore Architecture',exact:true}).click(); await capture('architecture');
 await page.goto(baseURL);
 await page.getByRole('button',{name:'Launch Interactive Demo',exact:true}).click();
 await page.locator('.account-card').filter({hasText:'Demo Checking'}).waitFor();
 await capture('dashboard');
 const destinations=[['accounts',null,'Accounts'],['transfer','Payments','Simulated Transfer'],['history',null,'Activity'],['risk','Payments','Payment Risk AI'],['fraud-intelligence','Intelligence','Fraud Intelligence'],['anomaly-detection','Intelligence','Anomaly Detection'],['model-performance','Intelligence','Model Performance'],['reliability-center','Reliability','Reliability Center'],['failure-lab','Reliability','Failure Simulation Lab'],['assistant',null,'Money Assistant'],['spending','More','Spending & Budgets']];
 for(const [name,menu,label] of destinations){
  if(menu)await page.locator('.horizontal-nav-tabs summary').filter({hasText:new RegExp(`^${menu}`)}).click();
  await page.locator('.horizontal-nav-tabs').getByRole('button',{name:label,exact:true}).click();
  await capture(name);
 }
 await fs.writeFile(`${root}/${phase}/audit.json`,JSON.stringify({measurements,issues},null,2));
}finally{await browser.close()}
