import { uploadLocalPackage, runConfiguredGame, toContractTimeSettings, uploadLocalAvatar } from '../src/client/SelfHostedClient';
import ServerTimeSettings from '../src/client/contracts/ServerTimeSettings';
import GameCreationResultCode from '../src/client/contracts/GameCreationResultCode';
import PackageType from '../src/client/contracts/PackageType';
import RunGameRequest2 from '../src/client/models/RunGameRequest2';
import RunGameRequest from '../src/client/contracts/RunGameRequest';

describe('self-hosted server adapter', () => {
	it('keeps button, ordinary, special and final answer timers distinct in the v2 contract', () => {
		const settings = {
			timeForThinkingOnQuestion: 5, timeForPrintingAnswer: 25,
			timeForThinkingOnSpecial: 30, timeForFinalThinking: 45,
		} as ServerTimeSettings;
		expect(toContractTimeSettings(settings)).toMatchObject({
			buttonPressing: 5, answering: 25, soloAnswering: 30, hiddenAnswering: 45,
		});
	});
	const fetchMock = jest.fn();
	const request2 = {} as RunGameRequest2;
	const request1 = {} as RunGameRequest;

	beforeEach(() => {
		global.fetch = fetchMock;
		fetchMock.mockReset();
	});

	it('uploads an avatar directly without SIContent', async () => {
		const data = new Blob(['image']);
		fetchMock.mockResolvedValue({ ok: true, json: async () => ({ uri: 'http://local:5080/avatars/id' }) });
		expect(await uploadLocalAvatar('http://local:5080/', data)).toBe('http://local:5080/avatars/id');
		expect(fetchMock).toHaveBeenCalledWith('http://local:5080/api/local/avatars', expect.objectContaining({ method: 'POST', body: data }));
	});

	it('reports an invalid avatar instead of changing its URI', async () => {
		fetchMock.mockResolvedValue({ ok: false, json: async () => ({ error: 'Only PNG and JPEG are supported.' }) });
		await expect(uploadLocalAvatar('', new Blob())).rejects.toThrow('Only PNG and JPEG');
	});

	it('uploads the raw package to the configured server and returns a local package descriptor', async () => {
		const data = new Blob(['package']);
		fetchMock.mockResolvedValue({ ok: true, json: async () => ({ packageId: 'local-id' }) });
		expect(await uploadLocalPackage('http://local:5080/', data)).toEqual({
			type: PackageType.LibraryItem, uri: 'local-id', contentServiceUri: null, secret: null, source: null,
		});
		expect(fetchMock).toHaveBeenCalledWith('http://local:5080/api/local/packages', expect.objectContaining({ method: 'POST', body: data }));
	});

	it('surfaces a rejected package error', async () => {
		fetchMock.mockResolvedValue({ ok: false, status: 400, json: async () => ({ error: 'Invalid SIQ' }) });
		await expect(uploadLocalPackage('', new Blob())).rejects.toThrow('Invalid SIQ');
	});

	it('does not accept a successful upload without a package ID', async () => {
		fetchMock.mockResolvedValue({ ok: true, json: async () => ({}) });
		await expect(uploadLocalPackage('', new Blob())).rejects.toThrow();
	});

	it('uses v2 for self-hosting and normalizes the successful response for the existing join flow', async () => {
		const client = { runGameAsync: jest.fn(), runGame2Async: jest.fn().mockResolvedValue({
			isSuccess: true, response: { hostUri: 'http://local:5080/', gameId: 7, isHost: true },
		}) };
		const result = await runConfiguredGame(client, request2, request1, true);
		expect(result).toMatchObject({ isSuccess: true, hostUri: 'http://local:5080/', gameId: 7, isHost: true });
		expect(client.runGame2Async).toHaveBeenCalledWith(request2);
		expect(client.runGameAsync).not.toHaveBeenCalled();
	});

	it('preserves v2 failure codes', async () => {
		const client = { runGameAsync: jest.fn(), runGame2Async: jest.fn().mockResolvedValue({
			isSuccess: false, error: { code: GameCreationResultCode.WrongGameSettings },
		}) };
		expect(await runConfiguredGame(client, request2, request1, true)).toMatchObject({
			isSuccess: false, errorType: GameCreationResultCode.WrongGameSettings,
		});
	});

	it('keeps the original v1 behavior outside self-hosted mode', async () => {
		const response = { isSuccess: true, gameId: 3 };
		const client = { runGameAsync: jest.fn().mockResolvedValue(response), runGame2Async: jest.fn() };
		expect(await runConfiguredGame(client, request2, request1, false)).toBe(response);
		expect(client.runGameAsync).toHaveBeenCalledWith(request1);
		expect(client.runGame2Async).not.toHaveBeenCalled();
	});
});
