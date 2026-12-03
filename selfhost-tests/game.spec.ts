import { test, expect, Page, BrowserContext } from '@playwright/test';
import JSZip from 'jszip';
import { readFile, writeFile } from 'fs/promises';
import path from 'path';

test('local SIQ upload, lobby, two players and a real GameRunner game', async ({ browser, baseURL }, testInfo) => {
	const externalRequests: string[] = [];
	const errors: string[] = [];
	const contexts: BrowserContext[] = [];
	const roomName = `Browser integration ${Date.now()}`;

	async function login(name: string, withAvatar = false): Promise<Page> {
		const context = await browser.newContext({ locale: 'en-US' });
		contexts.push(context);
		await context.addCookies([{ name: 'ACCEPT_LICENSE', value: '1', url: baseURL! }]);
		const page = await context.newPage();
		page.on('pageerror', error => errors.push(error.message));
		page.on('request', request => {
			if (request.url().startsWith('http') && !request.url().startsWith(baseURL!)) externalRequests.push(request.url());
		});
		await page.goto(baseURL!);
		await page.getByRole('textbox', { name: 'Your name' }).fill(name);
		if (withAvatar) {
			const upload = page.waitForResponse(response => response.url().endsWith('/api/local/avatars') && response.request().method() === 'POST');
			await page.getByLabel('Avatar selector').setInputFiles(path.resolve(__dirname, '../assets/images/sigame.png'));
			expect((await upload).ok()).toBe(true);
		}
		await page.getByRole('button', { name: 'Sign in', exact: true }).click();
		await page.getByRole('button', { name: 'ONLINE GAME', exact: true }).click();
		await expect(page.getByRole('button', { name: /^(NEW GAME|\+)$/ })).toBeVisible();
		console.log(`Lobby connected: ${name}`);
		return page;
	}

	try {
		const zip = new JSZip();
		zip.file('content.xml', `<?xml version="1.0" encoding="utf-8"?>
<package name="Browser Test" version="4" id="browser-test" xmlns="http://vladimirkhil.com/siq">
<rounds><round name="Round One" type="standart"><themes><theme name="Arithmetic"><questions>
<question price="100"><scenario><atom type="text">What is 2 plus 2?</atom><atom type="image">@test.png</atom></scenario>
<right><answer>4</answer></right></question>
<question price="200"><scenario><atom type="text">What is 3 plus 3?</atom></scenario><right><answer>6</answer></right></question>
</questions></theme></themes></round></rounds></package>`);
		zip.file('Images/test.png', await readFile(path.resolve(__dirname, '../assets/images/sigame.png')));
		const packagePath = testInfo.outputPath('browser.siq');
		await writeFile(packagePath, await zip.generateAsync({ type: 'nodebuffer' }));

		const host = await login('Browser Host');
		await expect(host.getByRole('button', { name: 'Play with random opponents' })).toHaveCount(0);
		await host.getByRole('button', { name: /^(NEW GAME|\+)$/ }).click();
		await host.locator('.newGameArea input[type=text]').fill(roomName);
		await host.getByRole('combobox', { name: 'Game role', exact: true }).selectOption('2');
		await host.getByRole('slider', { name: 'Players count' }).fill('2');
		await host.getByLabel('Game package file').setInputFiles(packagePath);
		await host.getByRole('button', { name: 'CREATE', exact: true }).click();
		await expect(host.getByRole('button', { name: 'Ready to play' })).toBeVisible();
		await expect(host).toHaveURL(/gameId=\d+/);
		console.log('Host created game');

		const playerA = await login('Browser Player A', true);
		const playerB = await login('Browser Player B');
		for (const player of [playerA, playerB]) {
			await player.getByText(roomName, { exact: true }).click();
			await player.getByRole('button', { name: 'Player', exact: true }).click();
			await expect(player.getByRole('button', { name: 'Ready to play' })).toBeVisible();
			console.log('Player joined game');
		}

		await expect(host.getByText('Browser Player A', { exact: true })).toBeVisible();
		await expect(host.getByText('Browser Player B', { exact: true })).toBeVisible();
		const remoteAvatar = host.locator('.playerAvatar[title^="Browser Player A"]');
		await expect(remoteAvatar).toHaveCSS('background-image', /\/avatars\//);
		await playerA.reload();
		await expect(playerA.getByRole('button', { name: 'Ready to play' })).toBeVisible();
		await expect(remoteAvatar).toHaveCSS('background-image', /\/avatars\//);
		for (const player of [playerA, playerB]) await player.getByRole('button', { name: 'Ready to play' }).click();
		await host.getByRole('button', { name: 'Ready to play' }).click();
		console.log('All participants ready');
		await expect(host.getByRole('button', { name: 'Ready to play' })).toHaveCount(0);
		await expect(host.getByText('Browser Test', { exact: true })).toBeVisible({ timeout: 30000 });
		await host.screenshot({ path: testInfo.outputPath('game-started.png') });
		await expect(host.getByText('Arithmetic', { exact: true })).toBeVisible({ timeout: 45000 });
		await expect(host.getByText('Select a person to start round', { exact: true })).toBeVisible();
		await host.getByText('Browser Player A', { exact: true }).click();
		await expect.poll(async () =>
			(await playerA.locator('.roundTable.selectable').count()) + (await playerB.locator('.roundTable.selectable').count())
		).toBeGreaterThan(0);
		const chooser = await playerA.locator('.roundTable.selectable').count() ? playerA : playerB;
		await chooser.getByText('100', { exact: true }).click();
		await expect(host.getByText('What is 2 plus 2?', { exact: true })).toBeVisible({ timeout: 15000 });
		const image = playerA.locator('img[src*="/media/"]');
		await expect(image).toBeVisible({ timeout: 15000 });
		await expect.poll(() => image.evaluate((element: HTMLImageElement) => element.complete && element.naturalWidth > 0)).toBe(true);
		await playerA.screenshot({ path: testInfo.outputPath('question-media.png') });
		console.log('Question and package image rendered');
		expect(errors).toEqual([]);
		expect(externalRequests).toEqual([]);
	} finally {
		for (const context of contexts) await context.close();
	}
});
