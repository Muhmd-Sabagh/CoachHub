// Browser smoke test (P10A): seeds a running API, then signs in as each role in headless Chromium at phone and
// desktop widths, opens every screen, and records stuck loading states, console errors, failed requests and a
// screenshot per page. P18 added the Arabic (right-to-left) runs and basic accessibility checks. It needs the API
// and the Angular dev server running; see README.md.
import { chromium } from 'playwright';
import { mkdir, writeFile } from 'node:fs/promises';
import { createServer } from 'node:net';

const web = process.env.SMOKE_WEB ?? 'http://localhost:65194';
const api = process.env.SMOKE_API ?? 'http://localhost:5197';
const admin = { login: process.env.SMOKE_ADMIN_EMAIL ?? 'admin@smoke.test', password: process.env.SMOKE_ADMIN_PASSWORD };
const out = process.env.SMOKE_OUT ?? 'smoke-results';
const tag = Date.now().toString(36).slice(-5);
const password = `Smoke-${tag}-Passw0rd!`;
const today = new Date().toISOString().slice(0, 10);
const smtpPort = Number(process.env.SMOKE_SMTP_PORT ?? 2525);
// Where the API sends real mail (staging), name two coaches and a client who already accepted their invitations instead.
const accepted = (name) => (process.env[`SMOKE_${name}_EMAIL`] ? { email: process.env[`SMOKE_${name}_EMAIL`], password: process.env[`SMOKE_${name}_PASSWORD`] } : null);
const languages = (process.env.SMOKE_LANGS ?? 'en,ar').split(',').map((x) => x.trim()).filter(Boolean);

if (!admin.password) throw new Error('Set SMOKE_ADMIN_PASSWORD to the bootstrap administrator password.');

async function call(token, method, path, body) {
  const response = await fetch(api + path, {
    method,
    headers: { 'Content-Type': 'application/json', ...(token ? { Authorization: `Bearer ${token}` } : {}) },
    body: body === undefined ? undefined : JSON.stringify(body),
  });
  if (!response.ok) throw new Error(`${method} ${path} → ${response.status}: ${await response.text()}`);
  const text = await response.text();
  return text ? JSON.parse(text) : null;
}
const login = async (who) => (await call(null, 'POST', '/api/v1/auth/login', who)).accessToken;

/**
 * Receives the API's mail on this computer (P25). Invitations are the only way to a login for coaches (P26) and clients.
 * `to(recipient)` waits for the message to one person.
 */
function mailbox() {
  const messages = [];
  const waiting = [];
  const deliver = (to, text) => {
    messages.push({ to, text });
    for (const x of waiting) if (to.includes(x.recipient)) x.resolve(text);
  };
  const server = createServer((socket) => {
    let data = false;
    let buffer = '';
    let to = '';
    socket.on('error', () => undefined);
    socket.write('220 smoke\r\n');
    socket.on('data', (chunk) => {
      buffer += chunk.toString('latin1');
      for (;;) {
        const end = buffer.indexOf(data ? '\r\n.\r\n' : '\r\n');
        if (end < 0) return;
        const text = buffer.slice(0, end);
        buffer = buffer.slice(end + (data ? 5 : 2));
        if (data) {
          data = false;
          socket.write('250 OK\r\n');
          deliver(to.toLowerCase(), text);
        } else if (/^DATA/i.test(text)) { data = true; socket.write('354 Go ahead\r\n');
        } else if (/^QUIT/i.test(text)) { socket.end('221 Bye\r\n');
        } else { if (/^RCPT/i.test(text)) to = text; socket.write('250 OK\r\n'); }
      }
    });
  });
  server.listen(smtpPort, '127.0.0.1');
  return {
    to: (recipient) => new Promise((resolve, reject) => {
      const received = messages.find((x) => x.to.includes(recipient));
      if (received) { resolve(received.text); return; }
      waiting.push({ recipient, resolve });
      setTimeout(() => reject(new Error(`No invitation arrived on port ${smtpPort} within 3 minutes; see "Communications" in README.md.`)), 180_000).unref();
    }),
    close: () => server.close(),
  };
}

/** The email and token of the invitation link, from the message's plain-text or HTML part. */
function invitation(mail) {
  const parts = mail.split(/\r\n--/).map((part) => {
    const [head, ...body] = part.split('\r\n\r\n');
    const text = body.join('\r\n\r\n');
    if (/transfer-encoding: *base64/i.test(head)) return Buffer.from(text.replace(/\s/g, ''), 'base64').toString('utf8');
    if (/transfer-encoding: *quoted-printable/i.test(head)) return text.replace(/=\r\n/g, '').replace(/=([0-9A-F]{2})/gi, (_, hex) => String.fromCharCode(parseInt(hex, 16)));
    return text;
  });
  const link = parts.map((part) => /https?:\/\/[^\s"<]*[?&]token=[^\s"<]*/.exec(part)?.[0]).find(Boolean);
  if (!link) throw new Error('The invitation email holds no link.');
  const query = new URL(link.replaceAll('&amp;', '&')).searchParams;
  return { email: query.get('email'), token: query.get('token') };
}

/** Two coaches and a client who accepted their invitations, and a little data on each screen. */
async function seed() {
  const adminToken = await login(admin);
  const mail = mailbox();
  const accept = async (email) => {
    await call(null, 'POST', '/api/v1/auth/password-reset/complete', { ...invitation(await mail.to(email)), newPassword: password });
    return { email, password };
  };
  // Coach A has a trial that ends within a week, so the coach's notice and the plan pages have something to show (P26).
  const currency = (await call(adminToken, 'GET', '/api/v1/reference-data/currencies?searchTerm=SMK')).items[0]
    ?? await call(adminToken, 'POST', '/api/v1/reference-data/currencies', { code: 'SMK', name: 'Smoke currency', symbol: null });
  const plan = await call(adminToken, 'POST', '/api/v1/admin/plans', { nameEn: `Smoke plan ${tag}`, nameAr: `باقة ${tag}`, price: 500, currencyId: currency.id,
    billingMonths: 1, maxActiveClients: 30, storageGigabytes: 5, isActive: true });
  const invite = (name, email, terms) => call(adminToken, 'POST', '/api/v1/admin/coaches', { displayName: `Coach ${name} ${tag}`, email, userName: null, ...terms });
  let [coachA, coachB] = [accepted('COACH_A'), accepted('COACH_B')];
  if (!coachA || !coachB) {
    [coachA, coachB] = [{ email: `coach.a.${tag}@smoke.test` }, { email: `coach.b.${tag}@smoke.test` }];
    await invite('A', coachA.email, { planId: plan.id, trialDays: 5 });
    const { id } = await invite('B', coachB.email, { planId: plan.id, trialDays: 0 });
    await call(adminToken, 'POST', `/api/v1/admin/coaches/${id}/plan/payments`, { amount: 500, paidOn: today, months: 1, reference: 'smoke' });
    [coachA, coachB] = [await accept(coachA.email), await accept(coachB.email)];
  }
  const coachToken = await login({ login: coachA.email, password: coachA.password });
  const clientEmail = `client.${tag}@smoke.test`;
  // A client who already accepted (staging) is coach A's own; otherwise a new one is invited.
  let clientLogin = accepted('CLIENT');
  const client = clientLogin
    ? (await call(coachToken, 'GET', `/api/v1/clients?searchTerm=${encodeURIComponent(clientLogin.email)}`)).items[0]
    : await call(coachToken, 'POST', '/api/v1/clients', { name: `Smoke Client ${tag}`, phone: null, email: clientEmail, joinDate: today });
  if (!client) throw new Error('SMOKE_CLIENT_EMAIL is not a client of coach A.');
  if (!clientLogin) {
    await call(coachToken, 'POST', `/api/v1/clients/${client.id}/invite`);
    clientLogin = await accept(clientEmail);
  }
  mail.close();
  // A default food and exercise that coach A changed or hid for their workspace (P28).
  const foodCategory = await call(adminToken, 'POST', '/api/v1/reference-data/food-categories', { nameEn: `Smoke foods ${tag}`, nameAr: `أطعمة ${tag}`, isActive: true });
  const food = { nameEn: `Smoke rice ${tag}`, nameAr: `أرز ${tag}`, foodCategoryId: foodCategory.id, baseUnit: 'Gram', servingSize: 100, caloriesPer100: 130,
    proteinPer100: 3, carbohydratesPer100: 28, fatPer100: 0.3, isActive: true, units: [{ id: null, nameEn: 'cup', nameAr: 'كوب', baseQuantity: 80 }] };
  const storedFood = await call(adminToken, 'POST', '/api/v1/nutrition/foods', food);
  await call(coachToken, 'PUT', `/api/v1/nutrition/foods/${storedFood.id}`, { ...food, caloriesPer100: 140, units: [...storedFood.units, { id: null, nameEn: 'bowl', nameAr: 'طبق', baseQuantity: 250 }] });
  const exerciseCategory = await call(adminToken, 'POST', '/api/v1/reference-data/exercise-categories', { nameEn: `Smoke moves ${tag}`, nameAr: `حركات ${tag}`, isActive: true });
  const muscle = (await call(adminToken, 'GET', '/api/v1/reference-data/muscle-groups')).items[0];
  const exercise = { nameEn: `Smoke press ${tag}`, nameAr: `ضغط ${tag}`, exerciseCategoryId: exerciseCategory.id, primaryMuscleGroupId: muscle.id, isActive: true };
  const storedExercise = await call(adminToken, 'POST', '/api/v1/training/exercises', exercise);
  await call(coachToken, 'PUT', `/api/v1/training/exercises/${storedExercise.id}`, { ...exercise, isActive: false });
  const clientToken = await login({ login: clientLogin.email, password: clientLogin.password });
  await call(clientToken, 'PUT', `/api/v1/me/progress/weight/${today}`, { weightKg: 81.2, notes: 'smoke' });
  await call(clientToken, 'PUT', `/api/v1/me/progress/steps/${today}`, { steps: 8400, notes: null });
  await call(clientToken, 'POST', '/api/v1/me/chat/messages', { text: 'Hello coach (smoke test)', mediaIds: [] });
  await call(coachToken, 'POST', `/api/v1/clients/${client.id}/chat/messages`, { text: 'Hi! (smoke test)', mediaIds: [] });
  await call(coachToken, 'PUT', `/api/v1/clients/${client.id}/calendar/training-days`, { weekdays: ['Monday', 'Wednesday', 'Friday'] });
  await call(coachToken, 'POST', '/api/v1/calendar/events', { clientId: client.id, kind: 'Event', title: 'Smoke event', date: today, visibleToClient: true });
  // Automatic steps the client is on (P31): the first has run, the second waits.
  await call(coachToken, 'POST', '/api/v1/group-messages', { text: 'Hi {name}! (smoke test to many)', clientIds: [client.id] });
  const steps = await call(coachToken, 'POST', '/api/v1/automations', { name: `Smoke steps ${tag}`, isActive: true, startsForNewClients: false, runsAt: '00:00:00',
    steps: [{ day: 1, kind: 'SendMessage', text: 'Welcome, {name}!' }, { day: 7, kind: 'SendMessage', text: 'How was your first week?' }] });
  await call(coachToken, 'POST', `/api/v1/clients/${client.id}/automations`, { automationId: steps.id });
  // Habits (P32): one to mark, one with an amount, one filled in from the steps above.
  const habit = { notes: null, unit: null, target: null, weekdays: ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday', 'Sunday'] };
  const stretch = await call(coachToken, 'POST', `/api/v1/clients/${client.id}/habits`, { ...habit, kind: 'CheckOff', name: 'Stretch', notes: 'Ten minutes' });
  await call(coachToken, 'POST', `/api/v1/clients/${client.id}/habits`, { ...habit, kind: 'Amount', name: 'Read', unit: 'pages', target: 10 });
  await call(coachToken, 'POST', `/api/v1/clients/${client.id}/habits`, { ...habit, kind: 'Steps', name: 'Walk', target: 8000 });
  await call(clientToken, 'PUT', `/api/v1/me/habits/${stretch.id}/days/${today}`, { value: 1 });
  // Coach A's own rules for clients, and an open offer to hand the client to coach B, still waiting for the client (P29).
  const rules = await call(coachToken, 'GET', '/api/v1/settings/subscriptions');
  await call(coachToken, 'PUT', '/api/v1/settings/subscriptions', { ...rules, rules: rules.rules.map((x) => (x.status === 'Expired' && x.feature === 'Files' ? { ...x, access: 'Blocked' } : x)) });
  const { offered } = await call(coachToken, 'GET', '/api/v1/handovers');
  if (!offered.some((x) => x.clientId === client.id)) await call(coachToken, 'POST', `/api/v1/clients/${client.id}/handover`, { coachEmail: coachB.email, message: 'Smoke handover' });
  return { coachA, coachB, clientLogin, clientId: client.id };
}

const coachPages = (clientId) => [
  '/dashboard', '/clients', `/clients/${clientId}`, '/subscriptions', '/assessments', '/automations', '/fitness-tests', '/calendar', '/messages', '/messages/many',
  '/check-ins', '/nutrition', '/training', '/plans', '/operations', '/audit', '/settings/branding', '/settings/reference-data',
  '/settings/plan', '/account',
];
const adminPages = ['/dashboard', '/coaches', '/platform-plans', '/nutrition', '/training', '/fitness-tests', '/accounts', '/audit', '/settings/branding',
  '/settings/reference-data', '/account'];
// The administrator has no screen about clients (P25): these addresses must lead back to the dashboard.
const closedToAdmin = (clientId) => coachPages(clientId).filter((path) => !adminPages.includes(path));
const clientPages = ['/app', '/app/nutrition', '/app/training', '/app/progress', '/app/habits', '/app/tests', '/app/calendar', '/app/chat', '/app/files',
  '/app/forms', '/app/account'];
// The client profile's tabs, opened by their buttons.
const profileTabs = ['overview', 'profile', 'workout', 'nutrition', 'diary', 'progress', 'measurements', 'photos', 'habits', 'checkins', 'tests', 'calendar',
  'reports', 'messages', 'files', 'automations'];

const viewports = { phone: { width: 390, height: 844 }, desktop: { width: 1366, height: 900 } };

/**
 * Basic accessibility checks on what is visible (P18): form controls without an accessible name, buttons and links
 * without a name, images without alt text, and the document language and direction.
 */
function accessibility(language) {
  const visible = (el) => { const r = el.getBoundingClientRect(); return r.width > 0 && r.height > 0 && getComputedStyle(el).visibility !== 'hidden'; };
  const named = (el) => Boolean((el.getAttribute('aria-label') ?? '').trim()
    || (el.getAttribute('aria-labelledby') ?? '').split(' ').some((id) => document.getElementById(id)?.textContent?.trim())
    || (el.labels && [...el.labels].some((l) => l.textContent.trim()))
    || (el.getAttribute('title') ?? '').trim());
  const issues = [];
  for (const el of document.querySelectorAll('input:not([type=hidden]), select, textarea')) {
    if (visible(el) && !named(el) && !(el.getAttribute('placeholder') ?? '').trim()) issues.push(`unlabelled ${el.tagName.toLowerCase()}${el.name ? ` "${el.name}"` : ''}`);
  }
  for (const el of document.querySelectorAll('button, a[href]')) {
    if (visible(el) && !el.textContent.trim() && !named(el) && !el.querySelector('img[alt]:not([alt=""]), [aria-label]')) issues.push(`unnamed ${el.tagName.toLowerCase()}.${el.className}`);
  }
  for (const el of document.querySelectorAll('img')) if (visible(el) && !el.hasAttribute('alt')) issues.push(`image without alt ${el.src.slice(-40)}`);
  if (document.documentElement.lang !== language) issues.push(`html lang is "${document.documentElement.lang}"`);
  if (document.documentElement.dir !== (language === 'ar' ? 'rtl' : 'ltr')) issues.push(`html dir is "${document.documentElement.dir}"`);
  return [...new Set(issues)];
}

/**
 * English left on an Arabic page (P19): visible text and labels with Latin words, outside elements marked
 * translate="no" (names, user text and other data). Product names, units and abbreviations are allowed.
 */
function untranslated() {
  const allowed = /\b(RPE|RIR|e1RM|1RM|PDF|CSV|ZIP|JPEG|PNG|WebP|Word|Excel|PowerPoint|IP|YouTube|Apple Health|Health Connect|English|CoachHub|EN|kg|ml|cm|bpm|Chrome|Firefox|Edge|Safari|Windows|Android|iOS|macOS|Linux)\b/g;
  const english = (text) => /[A-Za-z]{3,}/.test(text.replace(allowed, ' '));
  const visible = (el) => { const r = el.getBoundingClientRect(); return r.width > 0 && r.height > 0 && getComputedStyle(el).visibility !== 'hidden'; };
  const exempt = (el) => !el || el.closest('[translate="no"], script, style, noscript, option, svg, code');
  const found = new Set();
  const walker = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
  for (let node = walker.nextNode(); node; node = walker.nextNode()) {
    const text = node.textContent.trim();
    if (text && english(text) && !exempt(node.parentElement) && visible(node.parentElement)) found.add(text.slice(0, 60));
  }
  for (const el of document.querySelectorAll('[aria-label], [placeholder], [title], img[alt]')) {
    if (exempt(el) || !visible(el)) continue;
    for (const name of ['aria-label', 'placeholder', 'title', 'alt']) {
      const value = (el.getAttribute(name) ?? '').trim();
      if (value && english(value)) found.add(`${name}="${value.slice(0, 50)}"`);
    }
  }
  return [...found];
}

/** "Loading…" in either language: a screen still showing it after the wait is stuck (P10A). */
const loading = /^\s*(Loading|جارٍ التحميل)/i;

/** Roles whose screens must be fully Arabic: every role since P21. */
const translatedRoles = (process.env.SMOKE_TRANSLATED_ROLES ?? 'admin,coachA,coachB,client').split(',').map((x) => x.trim());

async function visit(page, role, viewport, path, results) {
  const errors = [];
  const failed = [];
  const onConsole = (message) => { if (message.type() === 'error') errors.push(message.text()); };
  const onError = (error) => errors.push(String(error));
  const onResponse = (response) => { if (response.url().includes('/api/') && response.status() >= 500) failed.push(`${response.status()} ${response.url()}`); };
  page.on('console', onConsole); page.on('pageerror', onError); page.on('response', onResponse);
  let stuck = false;
  try {
    await page.goto(web + path, { waitUntil: 'networkidle', timeout: 30000 });
    // No user input: a screen must show its data on its own (P10A).
    await page.waitForTimeout(1500);
    stuck = await page.getByText(loading).first().isVisible().catch(() => false);
  } catch (error) {
    errors.push(`navigation: ${error.message.split('\n')[0]}`);
  }
  const file = `${role}-${page.language}-${viewport}-${path.replace(/[^a-z0-9]+/gi, '_').replace(/^_|_$/g, '') || 'home'}.png`;
  await page.screenshot({ path: `${out}/${file}`, fullPage: true }).catch(() => undefined);
  const overflow = await page.evaluate(() => document.documentElement.scrollWidth > window.innerWidth + 1).catch(() => false);
  const a11y = await page.evaluate(accessibility, page.language).catch(() => []);
  const english = page.language === 'ar' && translatedRoles.includes(role) ? await page.evaluate(untranslated).catch(() => []) : [];
  // The client area is mobile first (P18): on a phone its tables must fit, not scroll sideways inside their card.
  if (role === 'client' && viewport === 'phone') {
    const wide = await page.evaluate(() => [...document.querySelectorAll('.table-scroll')]
      .filter((x) => x.getBoundingClientRect().width > 0 && x.scrollWidth > x.clientWidth + 1).length).catch(() => 0);
    if (wide) a11y.push(`${wide} table(s) scroll sideways on a phone`);
  }
  page.off('console', onConsole); page.off('pageerror', onError); page.off('response', onResponse);
  results.push({ role, language: page.language, viewport, path, stuck, overflow, a11y, english, errors, failed, screenshot: file });
}

async function signIn(page, who) {
  await page.goto(web + '/login', { waitUntil: 'networkidle' });
  await page.locator('input[formcontrolname="login"]').fill(who.email ?? who.login);
  await page.locator('input[formcontrolname="password"]').fill(who.password);
  await Promise.all([page.waitForURL((url) => !url.pathname.startsWith('/login'), { timeout: 20000 }), page.locator('button[type="submit"]').click()]);
}

await mkdir(out, { recursive: true });
const seeded = await seed();
const browser = await chromium.launch();
const results = [];
const roles = [
  { role: 'admin', who: admin, pages: adminPages },
  { role: 'coachA', who: seeded.coachA, pages: coachPages(seeded.clientId) },
  // Coach B must not see Coach A's client: the profile should say so, never show it.
  { role: 'coachB', who: seeded.coachB, pages: ['/dashboard', '/clients', `/clients/${seeded.clientId}`, '/messages', '/calendar'] },
  { role: 'client', who: seeded.clientLogin, pages: clientPages },
];
const only = process.env.SMOKE_ROLES?.split(',').map((x) => x.trim());
for (const language of languages) for (const { role, who, pages } of roles.filter((x) => !only || only.includes(x.role))) {
  for (const [viewport, size] of Object.entries(viewports)) {
    const context = await browser.newContext({ viewport: size, locale: language });
    // The app keeps the chosen language in localStorage (I18nService); Arabic switches the document to right-to-left.
    await context.addInitScript((value) => localStorage.setItem('coachhub.language', value), language);
    const page = await context.newPage();
    page.language = language;
    await signIn(page, who);
    for (const path of pages) await visit(page, role, viewport, path, results);
    if (role === 'admin') {
      for (const path of closedToAdmin(seeded.clientId)) {
        await page.goto(web + path, { waitUntil: 'networkidle' });
        const reached = new URL(page.url()).pathname;
        results.push({ role, language, viewport, path: `closed ${path}`, stuck: false, overflow: false, a11y: [], english: [],
          errors: reached === '/dashboard' ? [] : [`opened ${reached} instead of the dashboard`], failed: [], screenshot: '' });
      }
    }
    if (role === 'coachA') {
      await page.goto(`${web}/clients/${seeded.clientId}`, { waitUntil: 'networkidle' });
      for (const tab of profileTabs) {
        // Tabs are found by their id (P21), so the run works in either language.
        const button = page.locator(`[role="tab"][data-tab="${tab}"]`).first();
        if (!(await button.isVisible().catch(() => false))) { results.push({ role, language, viewport, path: `profile tab ${tab}`, stuck: false, overflow: false, a11y: [], english: [], errors: ['tab not found'], failed: [], screenshot: '' }); continue; }
        await button.click();
        await page.waitForLoadState('networkidle');
        await page.waitForTimeout(1200);
        const stuck = await page.getByText(loading).first().isVisible().catch(() => false);
        const overflow = await page.evaluate(() => document.documentElement.scrollWidth > window.innerWidth + 1);
        const a11y = await page.evaluate(accessibility, language).catch(() => []);
        const english = language === 'ar' && translatedRoles.includes(role) ? await page.evaluate(untranslated).catch(() => []) : [];
        const file = `${role}-${language}-${viewport}-profile-${tab.replace(/\W+/g, '_')}.png`;
        await page.screenshot({ path: `${out}/${file}`, fullPage: true });
        results.push({ role, language, viewport, path: `profile tab ${tab}`, stuck, overflow, a11y, english, errors: [], failed: [], screenshot: file });
      }
    }
    await context.close();
  }
}
await browser.close();

const problems = results.filter((x) => x.stuck || x.overflow || x.a11y.length || x.english.length || x.errors.length || x.failed.length);
await writeFile(`${out}/results.json`, JSON.stringify({ seeded: { clientId: seeded.clientId, tag }, results }, null, 2));
console.log(`Visited ${results.length} pages; ${problems.length} with findings.`);
for (const p of problems) console.log(`- ${p.role} ${p.language} ${p.viewport} ${p.path}: ${[p.stuck && 'stuck on Loading', p.overflow && 'horizontal scroll', ...p.a11y, ...p.english.map((x) => `English: ${x}`), ...p.errors, ...p.failed].filter(Boolean).join(' | ')}`);
