import IGameServerClient from './IGameServerClient';
import PackageInfo from './contracts/PackageInfo';
import PackageType from './contracts/PackageType';
import GameCreationResultCode from './contracts/GameCreationResultCode';
import RunGameRequest from './contracts/RunGameRequest';
import RunGameResponse from './contracts/RunGameResponse';
import RunGameRequest2 from './models/RunGameRequest2';
import ServerTimeSettings from './contracts/ServerTimeSettings';
import TimeSettings from './models/TimeSettings';

/** Uploads a profile image to the same server as the game. */
export async function uploadLocalAvatar(serverUri: string, data: Blob): Promise<string> {
	const response = await fetch(`${serverUri.replace(/\/$/, '')}/api/local/avatars`, {
		method: 'POST', headers: { 'Content-Type': 'application/octet-stream' }, body: data,
	});
	const result = await response.json();
	if (!response.ok) throw new Error(result.error || `Avatar upload failed: ${response.status}`);
	if (typeof result.uri !== 'string' || !result.uri) throw new Error('Server returned no avatar URI');
	return result.uri;
}

/** Preserves the desktop client's timer meanings when sending the v2 contract. */
export function toContractTimeSettings(settings: ServerTimeSettings): TimeSettings {
	return {
		questionSelection: settings.timeForChoosingQuestion,
		themeSelection: settings.timeForChoosingFinalTheme,
		playerSelection: settings.timeForGivingACat,
		buttonPressing: settings.timeForThinkingOnQuestion,
		buttonsAccepting: settings.buttonsAccepting,
		answering: settings.timeForPrintingAnswer,
		soloAnswering: settings.timeForThinkingOnSpecial,
		hiddenAnswering: settings.timeForFinalThinking,
		stakeMaking: settings.timeForMakingStake,
		showmanDecision: settings.timeForShowmanDecisions,
		round: settings.timeOfRound,
		buttonBlocking: settings.timeForBlockingButton,
		reflection: settings.timeForRightAnswer,
		image: settings.imageTime,
		partialImage: settings.partialImageTime,
		appellation: settings.timeForShowmanDecisions,
	};
}

/** Uploads SIQ directly to the local server, which replaces the external SIContent service. */
export async function uploadLocalPackage(serverUri: string, data: Blob): Promise<PackageInfo> {
	const response = await fetch(`${serverUri.replace(/\/$/, '')}/api/local/packages`, {
		method: 'POST', headers: { 'Content-Type': 'application/octet-stream' }, body: data,
	});
	const result = await response.json();

	if (!response.ok) {
		throw new Error(result.error || `Package upload failed: ${response.status}`);
	}

	if (typeof result.packageId !== 'string' || !result.packageId) {
		throw new Error('Server returned no package ID');
	}

	return { type: PackageType.LibraryItem, uri: result.packageId, contentServiceUri: null, secret: null, source: null };
}

/** Adapts v2 creation results to the existing join flow while retaining v1 for official servers. */
export async function runConfiguredGame(
	client: Pick<IGameServerClient, 'runGameAsync' | 'runGame2Async'>,
	request2: RunGameRequest2,
	request1: RunGameRequest,
	selfHosted: boolean,
): Promise<RunGameResponse> {
	if (!selfHosted) {
		return client.runGameAsync(request1);
	}

	const result = await client.runGame2Async(request2);

	return result.isSuccess
		? { isSuccess: true, ...result.response, hostUri: result.response.hostUri || '', errorType: GameCreationResultCode.Ok }
		: { isSuccess: false, hostUri: '', gameId: -1, isHost: false, errorType: result.error.code };
}
