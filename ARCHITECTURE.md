# Архитектура P2P VPN DHT

## Обзор

Приложение создаёт децентрализованную VPN-сеть без центральных серверов.
Все пиры равноправны, обнаружение происходит через DHT Kademlia.

## Сетевой стек

### Уровень 1: Транспорт (UDP)
- Один UDP-порт (по умолчанию 9876)
- Все сообщения: DHT, PEX, данные VPN — мультиплексированы через type byte
- NAT traversal: UDP hole punching через координацию DHT

### Уровень 2: DHT (Kademlia)
- 256-битное пространство ключей (SHA256 от public key)
- XOR-метрика для расстояния между узлами
- K=20 записей в каждом бакете
- Refresh каждые 60 секунд для активных бакетов
- Republish каждые 24 часа
- Операции: PING, STORE, FIND_NODE, FIND_VALUE

### Уровень 3: PEX (Peer Exchange)
- Каждый подключённый пир периодически отправляет список известных пиров
- Формат: список (NodeID, IP, Port, LastSeen)
- Интервал: каждые 30 секунд
- Дедупликация по NodeID

### Уровень 4: Криптография (Noise IK pattern)
- Handshake: Noise_IK_25519_ChaChaPoly_SHA256
- После handshake: ChaCha20-Poly1305 для каждого пакета
- Replay protection: 64-битные sequence numbers
- Каждый пир имеет статическую ключевую пару

### Уровень 5: VPN (TUN/Wintun)
- Wintun driver для Windows
- Каждый пир получает /24 IP из пула сети
- IP назначается через DHT: первый байт = hash(network_name) % 254 + 1
- ARP не нужен — L3 only
- MTU: 1400 (учитывая overhead шифрования)

## Форматы сообщений

### DHT Messages (type=0x01)
```
| Type (1) | Version (1) | MsgType (1) | TxID (16) | Sender NodeID (32) | Payload (var) |
```

MsgType:
- 0x01 = PING
- 0x02 = PONG
- 0x03 = FIND_NODE
- 0x04 = NODES
- 0x05 = STORE
- 0x06 = FIND_VALUE
- 0x07 = VALUE

### PEX Messages (type=0x02)
```
| Type (1) | PeerCount (2) | [NodeID(32) + IP(16) + Port(2) + LastSeen(4)] * N |
```

### VPN Data (type=0x03)
```
| Type (1) | SeqNum (8) | Nonce (24) | Ciphertext (var) |
```

Ciphertext содержит IP-пакет после расшифровки.

## Структура проекта

```
P2pVpnDht/
├── Core/
│   ├── Node.cs              — главный класс узла
│   ├── Config.cs            — конфигурация
│   └── NetworkName.cs       — хэш имени сети
├── Dht/
│   ├── KademliaEngine.cs    — ядро DHT
│   ├── KBucket.cs           — бакет K-ближайших
│   ├── NodeRecord.cs        — запись об узле
│   ├── Distance.cs          — XOR-метрика
│   └── RoutingTable.cs      — таблица маршрутизации
├── Pex/
│   ├── PexManager.cs        — управление PEX
│   └── PeerInfo.cs          — информация о пире
├── Crypto/
│   ├── NoiseHandshake.cs    — Noise IK handshake
│   ├── CipherSession.cs     — сессия шифрования
│   └── KeyPair.cs           — Ed25519 ключи
├── Transport/
│   ├── UdpTransport.cs      — UDP сокет
│   ├── MessageParser.cs     — парсинг сообщений
│   └── Multiplexer.cs       — мультиплексирование типов
├── Tun/
│   ├── WintunAdapter.cs     — Wintun адаптер
│   ├── IpPool.cs            — пул IP-адресов
│   └── PacketRouter.cs      — маршрутизация пакетов
└── Program.cs               — точка входа
```

## Безопасность

- Все данные шифруются end-to-end
- Replay attack protection через sequence numbers
- Sybil resistance: DHT distance metric + rate limiting
- Нет центрального сервера = нет single point of failure
