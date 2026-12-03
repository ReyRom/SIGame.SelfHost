import { test, expect } from '@playwright/test';
import JSZip from 'jszip';
import { readFile } from 'fs/promises';

test('package HTML runs scripts and communicates while isolated from the app', async ({ page, request }) => {
	const zip = new JSZip();
	zip.file('content.xml', `<package name="HTML regression" version="4" xmlns="http://vladimirkhil.com/siq">
<rounds><round name="Round" type="standart"><themes><theme name="HTML"><questions>
<question price="100"><scenario><atom type="html">@test question.html</atom></scenario>
<right><answer>OK</answer></right></question></questions></theme></themes></round></rounds></package>`);
	zip.file('Html/test%20question.html', `<!doctype html><meta charset="utf-8"><style>body{color:rgb(1,2,3)}</style>
<button id="answer" onclick="this.textContent='Clicked'">Answer</button><script>
new Function("document.body.dataset.executed='yes'")();
try { parent.document.body.dataset.escaped='yes'; } catch { document.body.dataset.isolated='yes'; }
parent.postMessage({type:'html-regression-ready'}, '*');
addEventListener('message', e => { if(e.data.action==='hello') document.body.dataset.hello='yes'; });
</script>`);
	const response = await request.post('/api/local/packages', { data: await zip.generateAsync({ type: 'nodebuffer' }) });
	expect(response.ok()).toBe(true);
	const { packageId } = await response.json();
	// Keep the real app origin without the login form's automatic focus handling.
	await page.goto('/health');
	await page.evaluate(src => {
		const frame = document.createElement('iframe');
		frame.title = 'HTML regression';
		frame.style.cssText = 'position:fixed;top:0;left:0;width:1000px;height:600px;z-index:2147483647';
		frame.sandbox.add('allow-scripts', 'allow-same-origin', 'allow-presentation');
		addEventListener('message', event => {
			if (event.source === frame.contentWindow && event.data.type === 'html-regression-ready') {
				document.body.dataset.htmlReady = 'yes';
				frame.contentWindow!.postMessage({ action: 'hello' }, '*');
			}
		});
		frame.src = src;
		document.body.appendChild(frame);
	}, `/media/${packageId}/Html/test%20question.html`);
	const frame = page.frameLocator('iframe[title="HTML regression"]');
	await expect(frame.locator('body')).toHaveAttribute('data-executed', 'yes');
	await expect(frame.locator('body')).toHaveAttribute('data-isolated', 'yes');
	await expect(frame.locator('body')).toHaveAttribute('data-hello', 'yes');
	await expect(page.locator('body')).toHaveAttribute('data-html-ready', 'yes');
	expect(await page.locator('body').getAttribute('data-escaped')).toBeNull();
	await frame.locator('#answer').click();
	await expect(frame.locator('#answer')).toHaveText('Clicked');
	await frame.locator('#answer').evaluate(element => { element.textContent = 'Answer'; });
	await frame.locator('#answer').press('Enter');
	await expect(frame.locator('#answer')).toHaveText('Clicked');
});

test('HTML files in a supplied SIQ are served and its flashlight question initializes', async ({ page, request }) => {
	test.skip(!process.env.SELFHOST_HTML_PACKAGE, 'Set SELFHOST_HTML_PACKAGE to check a real SIQ');
	const data = await readFile(process.env.SELFHOST_HTML_PACKAGE!);
	const zip = await JSZip.loadAsync(data);
	const response = await request.post('/api/local/packages', { data });
	expect(response.ok()).toBe(true);
	const { packageId } = await response.json();
	const htmlEntries = Object.keys(zip.files).filter(name => name.startsWith('Html/') && !zip.files[name].dir);
	expect(htmlEntries.length).toBeGreaterThan(0);
	for (const entry of htmlEntries) {
		const url = `/media/${packageId}/${entry.split('/').map(segment => encodeURIComponent(decodeURIComponent(segment))).join('/')}`;
		const media = await request.get(url);
		expect(media.ok(), entry).toBe(true);
		expect(media.headers()['content-type']).toContain('text/html');
	}
	await page.goto('/health');
	await page.evaluate(src => {
		const frame = document.createElement('iframe');
		frame.title = 'Real HTML question';
		frame.sandbox.add('allow-scripts', 'allow-same-origin', 'allow-presentation');
		frame.src = src;
		frame.style.cssText = 'position:fixed;top:0;left:0;width:1000px;height:600px;z-index:2147483647';
		document.body.appendChild(frame);
	}, `/media/${packageId}/Html/flashlight_6.html`);
	const frame = page.frameLocator('iframe[title="Real HTML question"]');
	await expect(frame.locator('#stage')).toBeVisible();
	await expect(frame.locator('#picture')).toHaveCSS('background-image', /data:image/);
	expect(await frame.locator('#picture').evaluate(element => new Promise<boolean>(resolve => {
		const image = new Image();
		image.onload = () => resolve(image.naturalWidth > 0);
		image.onerror = () => resolve(false);
		image.src = getComputedStyle(element).backgroundImage.slice(5, -2);
	}))).toBe(true);
	await page.locator('iframe[title="Real HTML question"]').screenshot({ path: test.info().outputPath('real-html-question.png') });
});
