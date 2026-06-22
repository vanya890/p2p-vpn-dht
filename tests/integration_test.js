const { execSync, spawn } = require('child_process');
const WebSocket = require('ws');

let pass = 0, fail = 0;
const results = [];

function assert(name, condition, detail) {
    if (condition) { pass++; results.push(`  PASS: ${name}`); }
    else { fail++; results.push(`  FAIL: ${name} — ${detail || ''}`); }
}

function sleep(ms) { return new Promise(r => setTimeout(r, ms)); }

function wsConnect(port) {
    return new Promise((resolve, reject) => {
        const ws = new WebSocket(`ws://127.0.0.1:${port}`);
        const t = setTimeout(() => { ws.close(); reject(new Error('timeout')); }, 5000);
        ws.on('open', () => { clearTimeout(t); resolve(ws); });
        ws.on('error', e => { clearTimeout(t); reject(e); });
    });
}

function wsSend(ws, msg) {
    return new Promise((resolve, reject) => {
        const t = setTimeout(() => reject(new Error('send timeout')), 8000);
        const handler = data => {
            clearTimeout(t);
            ws.removeListener('message', handler);
            resolve(JSON.parse(data.toString()));
        };
        ws.on('message', handler);
        ws.send(JSON.stringify(msg));
    });
}

async function run() {
    console.log('=== Full Integration Test: Two Nodes ===\n');

    const nodeA = 'http://127.0.0.1:8765';
    const nodeB_port = 8766;
    const nodeB = `http://127.0.0.1:${nodeB_port}`;

    // Phase 1: Start both nodes
    console.log('[Phase 1: Start nodes]');
    const procA = spawn('powershell', ['-Command', `Start-Process -FilePath "${__dirname}\\..\\P2pVpnDht\\publish\\P2pVpnDht.exe" -ArgumentList '--defaults','--port','19960','--network','integration-test'`], { stdio: 'ignore' });

    const procB = spawn('powershell', ['-Command', `Start-Process -FilePath "${__dirname}\\..\\P2pVpnDht\\publish\\P2pVpnDht.exe" -ArgumentList '--defaults','--port','19961','--network','integration-test','--bootstrap','127.0.0.1:19960'`], { stdio: 'ignore' });

    await sleep(6000);

    // Phase 2: Verify both nodes started
    console.log('\n[Phase 2: Verify nodes]');
    try {
        const rA = await (await fetch(`${nodeA}/api/status`)).json();
        assert('Node A started', !!rA.nodeId, JSON.stringify(rA));
    } catch (e) { assert('Node A started', false, e.message); }

    try {
        const rB = await (await fetch(`${nodeB}/api/status`)).json();
        assert('Node B started', !!rB.nodeId, JSON.stringify(rB));
    } catch (e) { assert('Node B started', false, e.message); }

    // Phase 3: Verify peer discovery via DHT
    console.log('\n[Phase 3: DHT peer discovery]');
    await sleep(15000); // Wait for DHT + connection maintenance

    let wsA, wsB;
    try {
        wsA = await wsConnect(8765);
        const peersA = await wsSend(wsA, { action: 'get_peers' });
        assert('Node A sees peers', Array.isArray(peersA) && peersA.length > 0, `found ${peersA.length} peers`);
    } catch (e) { assert('Node A sees peers', false, e.message); }

    try {
        wsB = await wsConnect(nodeB_port);
        const peersB = await wsSend(wsB, { action: 'get_peers' });
        assert('Node B sees peers', Array.isArray(peersB) && peersB.length > 0, `found ${peersB.length} peers`);
    } catch (e) { assert('Node B sees peers', false, e.message); }

    // Phase 4: Create channel on A, verify it on B
    console.log('\n[Phase 4: Channel sync]');
    try {
        const r = await wsSend(wsA, { action: 'create_channel', name: 'test-channel' });
        assert('Channel created on A', r.ok === true, JSON.stringify(r));
    } catch (e) { assert('Channel created on A', false, e.message); }

    await sleep(2000);

    try {
        const channelsB = await wsSend(wsB, { action: 'get_channels' });
        assert('Channel visible on B', channelsB.channels.some(c => c.name === 'test-channel'), JSON.stringify(channelsB));
    } catch (e) { assert('Channel visible on B', false, e.message); }

    // Phase 5: Send message A -> B
    console.log('\n[Phase 5: Message exchange]');
    try {
        const r = await wsSend(wsA, { action: 'send_message', channelId: 'general', text: 'Hello from Node A!' });
        assert('Message sent from A', r.ok === true, JSON.stringify(r));
    } catch (e) { assert('Message sent from A', false, e.message); }

    await sleep(2000);

    try {
        const msgsB = await wsSend(wsB, { action: 'get_messages', channelId: 'general' });
        assert('Message received on B', msgsB.messages.some(m => m.text === 'Hello from Node A!'), JSON.stringify(msgsB));
    } catch (e) { assert('Message received on B', false, e.message); }

    // Phase 6: Reaction
    console.log('\n[Phase 6: Reactions]');
    try {
        const msgs = await wsSend(wsA, { action: 'get_messages', channelId: 'general' });
        if (msgs.messages.length > 0) {
            const msgId = msgs.messages[msgs.messages.length - 1].id;
            const r = await wsSend(wsA, { action: 'add_reaction', channelId: 'general', messageId: msgId, emoji: '👍' });
            assert('Reaction added', r.ok === true, JSON.stringify(r));
        } else {
            assert('Reaction added', false, 'no messages to react to');
        }
    } catch (e) { assert('Reaction added', false, e.message); }

    // Phase 7: Roles
    console.log('\n[Phase 7: Roles]');
    try {
        const r = await wsSend(wsA, { action: 'get_roles' });
        assert('Roles accessible', r.roles !== undefined, JSON.stringify(r));
    } catch (e) { assert('Roles accessible', false, e.message); }

    // Phase 8: Settings
    console.log('\n[Phase 8: Settings]');
    try {
        const r = await wsSend(wsA, { action: 'get_settings' });
        assert('Settings accessible', r.displayName !== undefined, JSON.stringify(r));
    } catch (e) { assert('Settings accessible', false, e.message); }

    // Phase 9: DHT detail
    console.log('\n[Phase 9: DHT detail]');
    try {
        const r = await wsSend(wsA, { action: 'get_dht_detail' });
        assert('DHT detail', r.peerCount !== undefined && r.virtualIp !== undefined, JSON.stringify(r));
    } catch (e) { assert('DHT detail', false, e.message); }

    // Phase 10: Stats
    console.log('\n[Phase 10: Connection quality]');
    try {
        const r = await wsSend(wsA, { action: 'get_stats' });
        assert('Stats with uptime', typeof r.uptime === 'number' && r.uptime > 0, JSON.stringify(r));
    } catch (e) { assert('Stats with uptime', false, e.message); }

    // Cleanup
    try { wsA.close(); } catch {}
    try { wsB.close(); } catch {}

    try { execSync('Stop-Process -Name P2pVpnDht -Force', { stdio: 'ignore' }); } catch {}

    console.log('\n' + '='.repeat(50));
    console.log(`RESULTS: ${pass} PASS, ${fail} FAIL out of ${pass + fail} total`);
    console.log('='.repeat(50));
    results.forEach(r => console.log(r));
}

run().catch(e => { console.error('Error:', e); process.exit(1); });
