export default interface Config {
	/** Use the local GameRunner server, direct SIQ uploads and API v2. */
	selfHosted?: boolean;
	serverUri?: string;
	serverDiscoveryUri?: string;
	rootUri?: string;
	ads?: string;
	rewriteUrl?: boolean;
	registerServiceWorker?: boolean;
	enableNoSleep?: boolean;
	askForConsent?: boolean;
	siStatisticsServiceUri: string;
	appRegistryServiceUri: string;
	emojiCultures?: string[];
}
