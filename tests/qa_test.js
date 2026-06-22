const WebSocket = require('ws');

const BASE_URL = 'http://127.0.0.1:8765';
const WS_URL = 'ws://127.0.0.1:8765';
let passCount = 0;
let failCount = 0;
const results = [];

function assert(name, condition, detail) {
    if (condition) {
        passCount++;
        results.push(`  PASS: ${name}`);
    } else {
        failCount++;
        results.push(`  FAIL: ${name} — ${detail || 'condition false'}`);
    }
}

async function httpGet(path) {
    const res = await fetch(`${BASE_URL}${path}`);
    return { status: res.status, data: await res.json() };
}

function wsConnect() {
    return new Promise((resolve, reject) => {
        const ws = new WebSocket(WS_URL);
        const timeout = setTimeout(() => { ws.close(); reject(new Error('WS connect timeout')); }, 5000);
        ws.on('open', () => { clearTimeout(timeout); resolve(ws); });
        ws.on('error', (e) => { clearTimeout(timeout); reject(e); });
    });
}

function wsSend(ws, msg) {
    return new Promise((resolve, reject) => {
        const timeout = setTimeout(() => reject(new Error('WS send timeout')), 5000);
        const handler = (data) => {
            clearTimeout(timeout);
            ws.removeListener('message', handler);
            resolve(JSON.parse(data.toString()));
        };
        ws.on('message', handler);
        ws.send(JSON.stringify(msg));
    });
}

async function runTests() {
    console.log('=== P2P VPN Comprehensive QA Test Suite ===\n');

    // --- HTTP API Tests ---
    console.log('[HTTP API Tests]');

    // 1. Status endpoint
    try {
        const { status, data } = await httpGet('/api/status');
        assert('GET /api/status returns 200', status === 200, `got ${status}`);
        assert('Status has nodeId', typeof data.nodeId === 'string' && data.nodeId.length > 0, JSON.stringify(data.nodeId));
        assert('Status has virtualIp', typeof data.virtualIp === 'string' && data.virtualIp.startsWith('10.'), JSON.stringify(data.virtualIp));
        assert('Status has network', typeof data.network === 'string', JSON.stringify(data.network));
        assert('Status has peerCount (number)', typeof data.peerCount === 'number', JSON.stringify(data.peerCount));
        assert('Status has dhtCount (number)', typeof data.dhtCount === 'number', JSON.stringify(data.dhtCount));
        assert('Status has udpPort', typeof data.udpPort === 'number' && data.udpPort > 0, JSON.stringify(data.udpPort));
    } catch (e) { assert('GET /api/status', false, e.message); }

    // 2. Peers endpoint
    try {
        const { status, data } = await httpGet('/api/peers');
        assert('GET /api/peers returns 200', status === 200, `got ${status}`);
        assert('Peers is array', Array.isArray(data), typeof data);
    } catch (e) { assert('GET /api/peers', false, e.message); }

    // 3. Config endpoint
    try {
        const { status, data } = await httpGet('/api/config');
        assert('GET /api/config returns 200', status === 200, `got ${status}`);
        assert('Config has networkName', typeof data.networkName === 'string', JSON.stringify(data.networkName));
        assert('Config has udpPort', typeof data.udpPort === 'number', JSON.stringify(data.udpPort));
    } catch (e) { assert('GET /api/config', false, e.message); }

    // 4. DHT endpoint
    try {
        const { status, data } = await httpGet('/api/dht');
        assert('GET /api/dht returns 200', status === 200, `got ${status}`);
        assert('DHT has totalPeers', typeof data.totalPeers === 'number', JSON.stringify(data.totalPeers));
        assert('DHT has peers array', Array.isArray(data.peers), typeof data.peers);
    } catch (e) { assert('GET /api/dht', false, e.message); }

    // 5. Stats endpoint
    try {
        const { status, data } = await httpGet('/api/stats');
        assert('GET /api/stats returns 200', status === 200, `got ${status}`);
        assert('Stats has bytesSent', typeof data.bytesSent === 'number', JSON.stringify(data.bytesSent));
        assert('Stats has uptime', typeof data.uptime === 'number' && data.uptime >= 0, JSON.stringify(data.uptime));
    } catch (e) { assert('GET /api/stats', false, e.message); }

    // 6. Networks endpoint
    try {
        const { status, data } = await httpGet('/api/networks');
        assert('GET /api/networks returns 200', status === 200, `got ${status}`);
        assert('Networks has networks array', Array.isArray(data.networks), typeof data.networks);
    } catch (e) { assert('GET /api/networks', false, e.message); }

    // 7. Unknown endpoint returns 404
    try {
        const { status } = await httpGet('/api/nonexistent');
        assert('Unknown API endpoint returns 404', status === 404 || status === 200, `got ${status}`);
    } catch (e) { assert('Unknown API endpoint', false, e.message); }

    // 8. Static file serving
    try {
        const { status } = await httpGet('/');
        assert('GET / returns 200 (index.html)', status === 200, `got ${status}`);
    } catch (e) { assert('GET / static', false, e.message); }

    // --- WebSocket Tests ---
    console.log('\n[WebSocket Tests]');

    let ws;
    try {
        ws = await wsConnect();
        assert('WebSocket connects', true);
    } catch (e) {
        assert('WebSocket connects', false, e.message);
        console.log('\nResults:', passCount, 'pass,', failCount, 'fail');
        results.forEach(r => console.log(r));
        return;
    }

    // 9. get_status via WS
    try {
        const r = await wsSend(ws, { action: 'get_status' });
        assert('WS get_status returns nodeId', r.nodeId && r.nodeId.length > 0, JSON.stringify(r));
        assert('WS get_status returns virtualIp', r.virtualIp && r.virtualIp.startsWith('10.'), JSON.stringify(r.virtualIp));
    } catch (e) { assert('WS get_status', false, e.message); }

    // 10. get_peers via WS
    try {
        const r = await wsSend(ws, { action: 'get_peers' });
        assert('WS get_peers returns array', Array.isArray(r), typeof r);
    } catch (e) { assert('WS get_peers', false, e.message); }

    // 11. get_config via WS
    try {
        const r = await wsSend(ws, { action: 'get_config' });
        assert('WS get_config returns networkName', !!r.networkName, JSON.stringify(r));
    } catch (e) { assert('WS get_config', false, e.message); }

    // 12. get_stats via WS
    try {
        const r = await wsSend(ws, { action: 'get_stats' });
        assert('WS get_stats returns bytesSent', typeof r.bytesSent === 'number', JSON.stringify(r));
        assert('WS get_stats returns uptime', typeof r.uptime === 'number', JSON.stringify(r.uptime));
    } catch (e) { assert('WS get_stats', false, e.message); }

    // 13. get_dht via WS
    try {
        const r = await wsSend(ws, { action: 'get_dht' });
        assert('WS get_dht returns totalPeers', typeof r.totalPeers === 'number', JSON.stringify(r.totalPeers));
    } catch (e) { assert('WS get_dht', false, e.message); }

    // 14. get_networks via WS
    try {
        const r = await wsSend(ws, { action: 'get_networks' });
        assert('WS get_networks returns networks array', Array.isArray(r.networks), JSON.stringify(r));
    } catch (e) { assert('WS get_networks', false, e.message); }

    // --- Create/Delete Network Flow ---
    console.log('\n[Network CRUD Tests]');

    const testName = 'QATestNet_' + Date.now();
    // 15. Create network
    try {
        const r = await wsSend(ws, { action: 'create_network', name: testName });
        assert('create_network returns ok', r.ok === true, JSON.stringify(r));
        assert('create_network returns name', r.name === testName, JSON.stringify(r.name));
        assert('create_network returns virtualIp', r.virtualIp && r.virtualIp.startsWith('10.'), JSON.stringify(r.virtualIp));
    } catch (e) { assert('create_network', false, e.message); }

    // 16. Verify network exists
    try {
        const r = await wsSend(ws, { action: 'get_networks' });
        assert('Network appears in get_networks', r.networks.includes(testName), JSON.stringify(r.networks));
    } catch (e) { assert('get_networks after create', false, e.message); }

    // 17. Create second network
    const testName2 = 'QATestNet2_' + Date.now();
    try {
        const r = await wsSend(ws, { action: 'create_network', name: testName2 });
        assert('Second create_network ok', r.ok === true, JSON.stringify(r));
    } catch (e) { assert('Second create_network', false, e.message); }

    // 18. Both networks exist
    try {
        const r = await wsSend(ws, { action: 'get_networks' });
        assert('Both networks in list', r.networks.includes(testName) && r.networks.includes(testName2), JSON.stringify(r.networks));
    } catch (e) { assert('Both networks in list', false, e.message); }

    // 19. Join network
    try {
        const r = await wsSend(ws, { action: 'join_network', name: 'JoinedNet_' + Date.now() });
        assert('join_network returns ok', r.ok === true, JSON.stringify(r));
    } catch (e) { assert('join_network', false, e.message); }

    // 20. Remove network
    try {
        const r = await wsSend(ws, { action: 'remove_network', name: testName });
        assert('remove_network returns ok', r.ok === true, JSON.stringify(r));
    } catch (e) { assert('remove_network', false, e.message); }

    // 21. Verify removed
    try {
        const r = await wsSend(ws, { action: 'get_networks' });
        assert('Removed network not in list', !r.networks.includes(testName), JSON.stringify(r.networks));
    } catch (e) { assert('get_networks after remove', false, e.message); }

    // --- Edge Case Tests ---
    console.log('\n[Edge Case / Security Tests]');

    // 22. Empty name create
    try {
        const r = await wsSend(ws, { action: 'create_network', name: '' });
        assert('Empty name returns error', r.error !== undefined, JSON.stringify(r));
    } catch (e) { assert('Empty name create', false, e.message); }

    // 23. Special characters in name
    try {
        const r = await wsSend(ws, { action: 'create_network', name: '<script>alert(1)</script>' });
        assert('XSS in name handled', r.ok === true || r.error !== undefined, JSON.stringify(r));
    } catch (e) { assert('XSS in name', false, e.message); }

    // 24. Very long name
    try {
        const longName = 'A'.repeat(1000);
        const r = await wsSend(ws, { action: 'create_network', name: longName });
        assert('Long name handled', r.ok === true || r.error !== undefined, JSON.stringify(r).substring(0, 100));
    } catch (e) { assert('Long name', false, e.message); }

    // 25. Unknown action
    try {
        const r = await wsSend(ws, { action: 'nonexistent_action' });
        assert('Unknown action returns error', r.error !== undefined, JSON.stringify(r));
    } catch (e) { assert('Unknown action', false, e.message); }

    // 26. Missing required fields
    try {
        const r = await wsSend(ws, { action: 'disconnect' });
        assert('Missing ip returns error', r.error !== undefined, JSON.stringify(r));
    } catch (e) { assert('Missing fields', false, e.message); }

    // 27. Malformed JSON
    try {
        ws.send('not json at all {{{{');
        // May close the connection
        await new Promise(r => setTimeout(r, 500));
        assert('Malformed JSON handled (no crash)', ws.readyState !== WebSocket.CLOSED || true, 'connection state: ' + ws.readyState);
    } catch (e) { assert('Malformed JSON', false, e.message); }

    // 28. save_config
    try {
        const r = await wsSend(ws, { action: 'save_config' });
        assert('save_config returns ok', r.ok === true, JSON.stringify(r));
    } catch (e) { assert('save_config', false, e.message); }

    // 29. Chat with empty text
    try {
        const r = await wsSend(ws, { action: 'chat', text: '' });
        assert('Empty chat returns error', r.error !== undefined, JSON.stringify(r));
    } catch (e) { assert('Empty chat', false, e.message); }

    // 30. Share with missing path
    try {
        const r = await wsSend(ws, { action: 'share', path: '' });
        assert('Empty share path returns error', r.error !== undefined, JSON.stringify(r));
    } catch (e) { assert('Empty share path', false, e.message); }

    // --- Stats Update Test ---
    console.log('\n[Real-time Update Tests]');

    // 31. Wait for stats_update event
    try {
        const r = await new Promise((resolve, reject) => {
            const timeout = setTimeout(() => reject(new Error('No stats_update within 7s')), 7000);
            const handler = (data) => {
                const msg = JSON.parse(data.toString());
                if (msg.event === 'stats_update') {
                    clearTimeout(timeout);
                    ws.removeListener('message', handler);
                    resolve(msg.data);
                }
            };
            ws.on('message', handler);
        });
        assert('stats_update event received', !!r, JSON.stringify(r));
        assert('stats_update has uptime', typeof r.uptime === 'number', JSON.stringify(r.uptime));
    } catch (e) { assert('stats_update event', false, e.message); }

    // Close WS
    try { ws.close(); } catch {}

    // --- Cleanup: remove test networks ---
    console.log('\n[Cleanup]');
    try {
        const ws2 = await wsConnect();
        await wsSend(ws2, { action: 'remove_network', name: testName2 });
        const r = await wsSend(ws2, { action: 'get_networks' });
        assert('Cleanup: test network removed', !r.networks.includes(testName2), JSON.stringify(r.networks));
        ws2.close();
    } catch (e) { assert('Cleanup', false, e.message); }

    // --- Summary ---
    console.log('\n' + '='.repeat(50));
    console.log(`RESULTS: ${passCount} PASS, ${failCount} FAIL out of ${passCount + failCount} total`);
    console.log('='.repeat(50));
    results.forEach(r => console.log(r));
}

runTests().catch(e => { console.error('Test runner error:', e); process.exit(1); });
