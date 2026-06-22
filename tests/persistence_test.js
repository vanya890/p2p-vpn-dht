const WebSocket = require('ws');

let pass = 0, fail = 0;
const results = [];

function assert(name, condition, detail) {
    if (condition) { pass++; results.push(`  PASS: ${name}`); }
    else { fail++; results.push(`  FAIL: ${name} — ${detail || ''}`); }
}

function wsConnect() {
    return new Promise((resolve, reject) => {
        const ws = new WebSocket('ws://127.0.0.1:8765');
        const t = setTimeout(() => { ws.close(); reject(new Error('timeout')); }, 5000);
        ws.on('open', () => { clearTimeout(t); resolve(ws); });
        ws.on('error', e => { clearTimeout(t); reject(e); });
    });
}

function wsSend(ws, msg) {
    return new Promise((resolve, reject) => {
        const t = setTimeout(() => reject(new Error('send timeout')), 5000);
        const handler = data => {
            clearTimeout(t);
            ws.removeListener('message', handler);
            resolve(JSON.parse(data.toString()));
        };
        ws.on('message', handler);
        ws.send(JSON.stringify(msg));
    });
}

function sleep(ms) { return new Promise(r => setTimeout(r, ms)); }

async function run() {
    console.log('=== Persistence Test Suite ===\n');

    // Phase 1: Create networks
    console.log('[Phase 1: Create networks]');
    let ws = await wsConnect();
    const net1 = 'PersistTest_' + Date.now();
    const net2 = 'PersistTest2_' + Date.now();

    const r1 = await wsSend(ws, { action: 'create_network', name: net1 });
    assert('Create net1 ok', r1.ok === true);
    const r2 = await wsSend(ws, { action: 'create_network', name: net2 });
    assert('Create net2 ok', r2.ok === true);

    const list1 = await wsSend(ws, { action: 'get_networks' });
    assert('Both networks exist', list1.networks.includes(net1) && list1.networks.includes(net2), JSON.stringify(list1.networks));

    ws.close();

    // Phase 2: Restart app
    console.log('\n[Phase 2: Restart app]');
    console.log('  Waiting 3s for graceful shutdown...');
    await sleep(3000);

    // Start new instance (port 19921 to avoid conflict)
    const { execSync } = require('child_process');
    execSync('Start-Process -FilePath "P2pVpnDht\\publish\\P2pVpnDht.exe" -ArgumentList "--defaults --port 19921 --network persist-test"', { shell: 'powershell' });
    console.log('  Waiting 5s for startup...');
    await sleep(5000);

    // Phase 3: Verify persistence
    console.log('\n[Phase 3: Verify persistence]');
    ws = await wsConnect();

    const status = await wsSend(ws, { action: 'get_status' });
    assert('App started after restart', !!status.nodeId, JSON.stringify(status));

    const list2 = await wsSend(ws, { action: 'get_networks' });
    assert('Net1 persisted', list2.networks.includes(net1), JSON.stringify(list2.networks));
    assert('Net2 persisted', list2.networks.includes(net2), JSON.stringify(list2.networks));

    // Phase 4: Delete one, restart, verify deletion persists
    console.log('\n[Phase 4: Delete + restart]');
    await wsSend(ws, { action: 'remove_network', name: net1 });
    const afterDelete = await wsSend(ws, { action: 'get_networks' });
    assert('Net1 removed', !afterDelete.networks.includes(net1), JSON.stringify(afterDelete.networks));
    assert('Net2 still exists', afterDelete.networks.includes(net2));

    ws.close();
    await sleep(3000);
    execSync('Start-Process -FilePath "P2pVpnDht\\publish\\P2pVpnDht.exe" -ArgumentList "--defaults --port 19922 --network persist-test2"', { shell: 'powershell' });
    await sleep(5000);

    console.log('\n[Phase 5: Verify deletion persisted]');
    ws = await wsConnect();
    const list3 = await wsSend(ws, { action: 'get_networks' });
    assert('Net1 deleted persists', !list3.networks.includes(net1), JSON.stringify(list3.networks));
    assert('Net2 still after 2nd restart', list3.networks.includes(net2), JSON.stringify(list3.networks));

    ws.close();

    console.log('\n' + '='.repeat(50));
    console.log(`RESULTS: ${pass} PASS, ${fail} FAIL`);
    console.log('='.repeat(50));
    results.forEach(r => console.log(r));
}

run().catch(e => { console.error('Error:', e); process.exit(1); });
