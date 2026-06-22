const WebSocket = require('ws');

let pass = 0, fail = 0;
const results = [];

function assert(name, condition, detail) {
    if (condition) { pass++; results.push(`  PASS: ${name}`); }
    else { fail++; results.push(`  FAIL: ${name} — ${detail || ''}`); }
}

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
            const parsed = JSON.parse(data.toString());
            if (parsed.event) return; // skip broadcast events
            clearTimeout(t);
            ws.removeListener('message', handler);
            resolve(parsed);
        };
        ws.on('message', handler);
        ws.send(JSON.stringify(msg));
    });
}

function sleep(ms) { return new Promise(r => setTimeout(r, ms)); }

async function run() {
    console.log('=== Full Regression Test Suite ===\n');

    const ws = await wsConnect(8765);

    // === 1. STATUS & CONFIG ===
    console.log('[1. Status & Config]');
    {
        const r = await wsSend(ws, { action: 'get_status' });
        assert('get_status: nodeId', typeof r.nodeId === 'string');
        assert('get_status: virtualIp', r.virtualIp?.startsWith('10.'));
        assert('get_status: network', typeof r.network === 'string');
        assert('get_status: peerCount', typeof r.peerCount === 'number');
        assert('get_status: dhtCount', typeof r.dhtCount === 'number');
        assert('get_status: udpPort', typeof r.udpPort === 'number');
    }
    {
        const r = await wsSend(ws, { action: 'get_config' });
        assert('get_config: networkName', typeof r.networkName === 'string');
        assert('get_config: udpPort', typeof r.udpPort === 'number');
        assert('get_config: camelCase', r.networkName !== undefined && r.udpPort !== undefined);
    }
    {
        const r = await wsSend(ws, { action: 'get_stats' });
        assert('get_stats: bytesSent', typeof r.bytesSent === 'number');
        assert('get_stats: uptime', typeof r.uptime === 'number' && r.uptime > 0);
    }

    // === 2. PEERS ===
    console.log('\n[2. Peers]');
    {
        const r = await wsSend(ws, { action: 'get_peers' });
        assert('get_peers: is array', Array.isArray(r));
    }
    {
        const r = await wsSend(ws, { action: 'get_dht' });
        assert('get_dht: totalPeers', typeof r.totalPeers === 'number');
        assert('get_dht: peers array', Array.isArray(r.peers));
    }
    {
        const r = await wsSend(ws, { action: 'get_dht_detail' });
        assert('get_dht_detail: nodeId', typeof r.nodeId === 'string');
        assert('get_dht_detail: uptime', typeof r.uptime === 'number');
        assert('get_dht_detail: bytesSent', typeof r.bytesSent === 'number');
    }

    // === 3. CHANNELS ===
    console.log('\n[3. Channels]');
    {
        const r = await wsSend(ws, { action: 'get_channels' });
        assert('get_channels: has channels', r.channels !== undefined && Array.isArray(r.channels));
        assert('get_channels: has general', r.channels?.some(c => c.name === 'general'));
    }
    const testCh = 'test_ch_' + Date.now();
    {
        const r = await wsSend(ws, { action: 'create_channel', name: testCh });
        assert('create_channel: ok', r.ok === true);
        assert('create_channel: has name', r.name === testCh);
    }
    {
        const r = await wsSend(ws, { action: 'get_channels' });
        assert('channel exists after create', r.channels?.some(c => c.name === testCh));
    }
    {
        const r = await wsSend(ws, { action: 'delete_channel', channelId: testCh });
        assert('delete_channel: ok', r.ok === true);
    }

    // === 4. MESSAGES ===
    console.log('\n[4. Messages]');
    const testMsg = 'Regression test ' + Date.now();
    {
        const r = await wsSend(ws, { action: 'send_message', channelId: 'general', text: testMsg });
        assert('send_message: ok', r.ok === true);
        assert('send_message: has id', typeof r.id === 'string');
    }
    {
        const r = await wsSend(ws, { action: 'get_messages', channelId: 'general' });
        assert('get_messages: returns array', Array.isArray(r.messages));
        assert('get_messages: message found', r.messages?.some(m => m.text === testMsg));
    }

    // === 5. SEARCH ===
    console.log('\n[5. Search]');
    {
        const r = await wsSend(ws, { action: 'search_messages', query: 'Regression' });
        assert('search_messages: returns array', Array.isArray(r.messages));
        assert('search_messages: finds result', r.messages?.length > 0);
    }

    // === 6. REACTIONS ===
    console.log('\n[6. Reactions]');
    let reactionMsgId = null;
    {
        const msgs = await wsSend(ws, { action: 'get_messages', channelId: 'general' });
        if (msgs.messages?.length > 0) reactionMsgId = msgs.messages[msgs.messages.length - 1].id;
    }
    if (reactionMsgId) {
        {
            const r = await wsSend(ws, { action: 'add_reaction', channelId: 'general', messageId: reactionMsgId, emoji: '👍' });
            assert('add_reaction: ok', r.ok === true);
        }
        {
            const r = await wsSend(ws, { action: 'remove_reaction', channelId: 'general', messageId: reactionMsgId, emoji: '👍' });
            assert('remove_reaction: ok', r.ok === true);
        }
    }

    // === 7. PIN/UNPIN ===
    console.log('\n[7. Pin/Unpin]');
    if (reactionMsgId) {
        {
            const r = await wsSend(ws, { action: 'pin_message', channelId: 'general', messageId: reactionMsgId });
            assert('pin_message: ok', r.ok === true);
        }
        {
            const r = await wsSend(ws, { action: 'get_pinned', channelId: 'general' });
            assert('get_pinned: returns array', Array.isArray(r.messages));
        }
        {
            const r = await wsSend(ws, { action: 'unpin_message', channelId: 'general', messageId: reactionMsgId });
            assert('unpin_message: ok', r.ok === true);
        }
    }

    // === 8. ROLES ===
    console.log('\n[8. Roles]');
    {
        const r = await wsSend(ws, { action: 'get_roles' });
        assert('get_roles: returns roles', Array.isArray(r.roles));
    }

    // === 9. DMs ===
    console.log('\n[9. Direct Messages]');
    {
        const r = await wsSend(ws, { action: 'get_dm_conversations' });
        assert('get_dm_conversations: returns array', Array.isArray(r.conversations));
    }

    // === 10. SETTINGS ===
    console.log('\n[10. Settings]');
    {
        const r = await wsSend(ws, { action: 'get_settings' });
        assert('get_settings: displayName', typeof r.displayName === 'string');
        assert('get_settings: avatarColor', typeof r.avatarColor === 'string');
        assert('get_settings: nodeId', typeof r.nodeId === 'string');
        assert('get_settings: statusText', 'statusText' in r);
        assert('get_settings: userStatus', 'userStatus' in r);
    }
    {
        const r = await wsSend(ws, { action: 'update_settings', displayName: 'TestUser', statusText: 'testing' });
        assert('update_settings: ok', r.ok === true);
    }
    {
        const r = await wsSend(ws, { action: 'get_settings' });
        assert('settings persisted', r.displayName === 'TestUser' && r.statusText === 'testing');
    }

    // === 11. NETWORKS ===
    console.log('\n[11. Networks]');
    {
        const r = await wsSend(ws, { action: 'get_networks' });
        assert('get_networks: returns array', Array.isArray(r.networks));
    }
    const testNet = 'testnet_' + Date.now();
    {
        const r = await wsSend(ws, { action: 'create_network', name: testNet });
        assert('create_network: ok', r.ok === true);
    }
    {
        const r = await wsSend(ws, { action: 'get_networks' });
        assert('network exists after create', r.networks?.includes(testNet));
    }
    {
        const r = await wsSend(ws, { action: 'remove_network', name: testNet });
        assert('remove_network: ok', r.ok === true);
    }

    // === 12. INVITES ===
    console.log('\n[12. Invites]');
    {
        const r = await wsSend(ws, { action: 'generate_invite' });
        assert('generate_invite: ok', r.ok === true);
        assert('generate_invite: has code', typeof r.code === 'string');
        assert('generate_invite: has path', typeof r.path === 'string');
    }

    // === 13. NETWORK HEALTH ===
    console.log('\n[13. Network Health]');
    {
        const r = await wsSend(ws, { action: 'get_network_health' });
        assert('get_network_health: uptime', typeof r.uptime === 'number');
        assert('get_network_health: bytesSent', typeof r.bytesSent === 'number');
        assert('get_network_health: channels', typeof r.channels === 'number');
        assert('get_network_health: totalMessages', typeof r.totalMessages === 'number');
        assert('get_network_health: avgLatency', typeof r.avgLatency === 'number');
    }

    // === 14. MARK READ ===
    console.log('\n[14. Read Status]');
    {
        const r = await wsSend(ws, { action: 'mark_read', channelId: 'general' });
        assert('mark_read: ok', r.ok === true);
    }

    // === 15. SAVE CONFIG ===
    console.log('\n[15. Config]');
    {
        const r = await wsSend(ws, { action: 'save_config' });
        assert('save_config: ok', r.ok === true);
    }

    // === 16. ERROR HANDLING ===
    console.log('\n[16. Error Handling]');
    {
        const r = await wsSend(ws, { action: 'unknown_action' });
        assert('unknown action: returns error', r.error !== undefined);
    }
    {
        const r = await wsSend(ws, { action: 'send_message', channelId: 'general', text: '' });
        assert('empty message: returns error', r.error !== undefined);
    }
    {
        const r = await wsSend(ws, { action: 'create_channel', name: '' });
        assert('empty channel name: returns error', r.error !== undefined);
    }

    // === 17. FILE TRANSFERS ===
    console.log('\n[17. File Transfers]');
    {
        const r = await wsSend(ws, { action: 'get_transfers' });
        assert('get_transfers: returns array', Array.isArray(r.transfers));
    }

    ws.close();

    // Cleanup
    await sleep(200);
    const cleanup = await wsConnect(8765);
    await wsSend(cleanup, { action: 'update_settings', displayName: 'User', statusText: '' });
    cleanup.close();

    console.log('\n' + '='.repeat(60));
    console.log(`RESULTS: ${pass} PASS, ${fail} FAIL out of ${pass + fail} total`);
    console.log('='.repeat(60));
    results.forEach(r => console.log(r));
}

run().catch(e => { console.error('Test runner error:', e.message); process.exit(1); });
