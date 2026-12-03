// A dependency-free probe of SignalR's JSON WebSocket protocol.
// SIOnline uses MessagePack instead; the automated smoke test covers that transport.
const $ = id => document.getElementById(id);
const separator = '\u001e';
let socket, joined = false, nextId = 0, pending = new Map();
function log(value) {
  const area = $('log');
  area.textContent = (area.textContent + '\n' + (typeof value === 'string' ? value : JSON.stringify(value))).slice(-60000);
  area.scrollTop = area.scrollHeight;
}
function controls(connected) {
  joined = connected;
  document.querySelectorAll('.command,.connected').forEach(button => { button.disabled = !connected; });
  $('join').disabled = connected;
  $('leave').disabled = !socket;
}
async function json(url, body) {
  const response = await fetch(url, {method:'POST', headers:{'Content-Type':'application/json'}, body:JSON.stringify(body)});
  const result = await response.json();
  if (!response.ok) throw new Error(result.detail || result.error || JSON.stringify(result));
  return result;
}
function invoke(target, ...args) {
  if (!socket || socket.readyState !== WebSocket.OPEN) return Promise.reject(new Error('Нет подключения'));
  const invocationId = String(++nextId);
  return new Promise((resolve,reject) => {
    const timeout = setTimeout(() => { pending.delete(invocationId); reject(new Error('Сервер не ответил')); }, 15000);
    pending.set(invocationId, {resolve,reject,timeout});
    socket.send(JSON.stringify({type:1,invocationId,target,arguments:args}) + separator);
  });
}
function close() {
  socket?.close(); socket = undefined;
  for (const item of pending.values()) { clearTimeout(item.timeout); item.reject(new Error('Соединение закрыто')); }
  pending.clear(); controls(false);
}
async function connect() {
  const response = await fetch('/sihost/negotiate?negotiateVersion=1', {method:'POST'});
  if (!response.ok) throw new Error('Не удалось согласовать SignalR');
  const negotiation = await response.json();
  const url = new URL('/sihost', location.href);
  url.protocol = location.protocol === 'https:' ? 'wss:' : 'ws:';
  url.searchParams.set('id', negotiation.connectionToken);
  const connection = new WebSocket(url);
  socket = connection;
  await new Promise((resolve,reject) => {
    let handshaken = false, buffer = '';
    const deadline = setTimeout(() => { reject(new Error('Тайм-аут подключения')); close(); },15000);
    connection.onopen = () => connection.send(JSON.stringify({protocol:'json',version:1}) + separator);
    connection.onerror = () => { clearTimeout(deadline); reject(new Error('Ошибка WebSocket')); };
    connection.onclose = () => {
      clearTimeout(deadline);
      if (socket === connection) close();
      if (!handshaken) reject(new Error('Соединение закрыто'));
      log('Отключено');
    };
    connection.onmessage = event => {
      buffer += event.data;
      let end;
      while ((end = buffer.indexOf(separator)) >= 0) {
        const message = JSON.parse(buffer.slice(0,end)); buffer = buffer.slice(end+1);
        if (!handshaken) {
          clearTimeout(deadline);
          if (message.error) { reject(new Error(message.error)); close(); return; }
          handshaken = true; resolve(); continue;
        }
        if (message.type === 3) {
          const call = pending.get(message.invocationId);
          if (call) { clearTimeout(call.timeout); pending.delete(message.invocationId); message.error ? call.reject(new Error(message.error)) : call.resolve(message.result); }
        } else if (message.type === 1) {
          log({event:message.target, data:message.arguments});
          if (message.target === 'Disconnect') close();
        } else if (message.type === 7) { log(message.error || 'Сервер закрыл соединение'); close(); }
      }
    };
  });
}
setInterval(() => { if(socket?.readyState === WebSocket.OPEN) socket.send('{"type":6}' + separator); },10000);
async function send(text, isSystem = true) {
  if (!joined) throw new Error('Сначала подключитесь к комнате');
  await invoke('SendMessage',{Text:text,IsSystem:isSystem,Sender:$('userName').value,Receiver:isSystem ? '@' : '*'});
}
function action(id, callback) {
  $(id).onclick = async () => { try { await callback(); } catch(error) { log(error.message); } };
}
action('create', async () => {
  const file = $('package').files[0];
  if (!file) throw new Error('Выберите .siq');
  $('create').disabled = true;
  try {
    const response = await fetch('/api/local/packages',{method:'POST',headers:{'Content-Type':'application/octet-stream'},body:file});
    const upload = await response.json();
    if (!response.ok) throw new Error(upload.error || 'Ошибка загрузки');
    const account = name => ({name,type:'Human',gender:'Male',avatarUri:''});
    const result = await json('/api/v2/games',{
      roomSettings:{hostName:$('hostName').value,showman:account($('hostName').value),
        players:Array.from({length:Math.min(12,Math.max(1,Number($('seats').value)))},()=>account('')),
        name:$('roomName').value,password:$('createPassword').value,voiceChatUri:'',isPrivate:false,isAutomatic:false},
      rulesSettings:{preloadRoundContent:false},timeSettings:{},language:'ru-RU',
      packageInfo:{type:'LibraryItem',uri:upload.packageId},computerAccounts:[]
    });
    $('gameId').value=result.gameId; $('userName').value=$('hostName').value;
    $('password').value=$('createPassword').value;
    $('created').textContent='Комната № '+result.gameId+' создана. Теперь подключитесь как ведущий.';
  } finally { $('create').disabled=false; }
});
action('join', async () => {
  if (socket) close();
  await connect();
  const result = await invoke('JoinGame2',{GameId:Number($('gameId').value),UserName:$('userName').value,
    Role:$('role').value,Sex:'Male',Password:$('password').value,Pin:null,AuthorizationMode:'None'});
  if(result!=='Success') { close(); throw new Error(result); }
  controls(true); log('Вход выполнен'); await send('INFO');
});
action('leave', async () => close());
action('sendAnswer',()=>send('ANSWER\n'+$('answer').value));
action('sendChat',()=>send($('chat').value,false));
action('sendRaw',()=>send($('raw').value));
document.querySelectorAll('.command').forEach(button => {
  button.onclick=()=>send(button.dataset.command).catch(error=>log(error.message));
});
fetch('/health').then(response=>{if(!response.ok)throw new Error();$('status').textContent='Сервер доступен · ASP.NET Core + GameRunner';})
  .catch(()=>{$('status').textContent='Сервер недоступен';});
