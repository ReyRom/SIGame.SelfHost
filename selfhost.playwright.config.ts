// This configuration is a development tool, not part of the shipped client.
// eslint-disable-next-line import/no-extraneous-dependencies
import { defineConfig } from '@playwright/test';

export default defineConfig({
	testDir: './selfhost-tests',
	workers: 1,
	fullyParallel: false,
	timeout: 120000,
	expect: { timeout: 15000 },
	reporter: 'list',
	use: {
		actionTimeout: 15000,
		navigationTimeout: 15000,
		baseURL: process.env.SELFHOST_URL || 'http://localhost:5080',
		channel: 'msedge',
		locale: 'en-US',
		viewport: { width: 1440, height: 1000 },
		screenshot: 'only-on-failure',
		trace: 'retain-on-failure',
	},
});
