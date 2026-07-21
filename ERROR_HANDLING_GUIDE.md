# Error Handling Pattern Documentation

## Overview

This document describes the comprehensive error handling improvements implemented across the P2P VPN DHT codebase.

## Architecture

### 1. Centralized Error Handler Service (.NET)

**Location:** `P2pVpnDht/Services/ErrorHandler.cs`

The `ErrorHandler` service provides:
- **Error Severity Levels**: Warning, Error, Critical
- **User Notification Pattern**: Consistent user-facing error messages
- **Error Aggregation**: Track error rates and patterns
- **Correlation ID Integration**: Link errors across components
- **Context Tracking**: Component, operation, timestamp, additional data

**Usage Pattern:**
```csharp
try {
    // operation
} catch (Exception ex) when (ex is NetworkException) {
    _errorHandler.HandleError(ex, ErrorSeverity.Error, 
        "Network", "OperationName", 
        "User-friendly message",
        "Additional context");
}
```

### 2. Error Metrics Collection (.NET)

**Location:** `P2pVpnDht/Services/ErrorMetrics.cs`

The `ErrorMetrics` class provides:
- **Per-Component Tracking**: Monitor error rates per component
- **Error Spike Detection**: Alert when error rates exceed thresholds
- **Pattern Recognition**: Identify recurring error patterns
- **UI Broadcasting**: Report metrics to frontend via WebSocket

**Key Features:**
- Automatic spike detection (10 errors, >5 in last minute triggers alert)
- Error pattern aggregation for root cause analysis
- Metric broadcasting to frontend for real-time monitoring

### 3. Correlation ID System (.NET)

**Location:** `P2pVpnDht/Core/CorrelationIdManager.cs`

The `CorrelationIdManager` provides:
- **Unique Operation IDs**: Each operation gets a unique correlation ID
- **Context Propagation**: IDs flow through async operations
- **Request Tracing**: Enable distributed tracing across components

**Usage:**
```csharp
var correlationId = CorrelationIdManager.GetCurrentCorrelationId();
_logger.LogInformation("[{CorrelationId}] Operation started", correlationId);
```

## Async Error Handling Improvements

### Node.cs: InitiateHandshakeAsync (Lines 657-710)

**Before:** No try-catch, unhandled exceptions
**After:** Comprehensive error handling with correlation IDs

**Key Changes:**
- Try-catch blocks around critical operations
- SocketException handling with user-friendly messages
- OperationCanceledException special handling
- Error context with correlation IDs and endpoint information

### FileShareService.cs: FinalizeTransfer (Lines 290-335)

**Before:** Basic error logging only
**After:** Full error handling with user notification

**Key Changes:**
- Error severity categorization
- User-facing error messages
- Context including source/destination paths
- Correlation ID integration

### WintunAdapter.cs: ReceiveLoopAsync (Lines 171-230)

**Before:** Generic error logging
**After:** Error tracking with retry logic

**Key Changes:**
- Error count tracking and spike detection
- Graceful degradation (10 consecutive errors warning)
- Detailed error context
- Correlation ID for each loop iteration

## Frontend Error Handling Improvements

### useBackend.ts: WebSocket Error Handling

**Location:** `ui/src/hooks/useBackend.ts`

**Improvements:**

1. **Connection Quality Indicators**
   - Tracks connection quality: excellent, good, fair, poor, disconnected
   - Updates based on WebSocket events

2. **Enhanced Disconnection Handling**
   - Close code and reason logging
   - Context-aware error messages
   - Automatic reconnection with backoff

3. **Error Context**
   - Each connection attempt gets correlation ID
   - Error context includes timestamp, URL, ready state
   - Detailed error messages for troubleshooting

4. **Recovery Patterns**
   - Exponential backoff (1s to 30s)
   - Connection quality notifications
   - Automatic reconnection on network恢复

## Error Severity Levels

| Level | Value | Usage | User Notification |
|-------|-------|-------|-------------------|
| Warning | 0 | Non-critical issues | Optional |
| Error | 1 | Failed operations | Yes |
| Critical | 2 | System failure risk | Immediate |

## Error Context Fields

```csharp
{
    Component: "ComponentName",
    Operation: "OperationName",
    Timestamp: DateTime.UtcNow,
    CorrelationId: "unique-id",
    AdditionalData: "Context-specific info"
}
```

## Error Recovery Patterns

### Network Partition Recovery
- Automatic retry with exponential backoff
- Connection quality monitoring
- Graceful degradation when peer unavailable

### File Transfer Resumption
- Chunk-based transfers
- Progress tracking
- Automatic retry on failure
- Integrity verification via SHA256 hash

### DHT Table Stabilization
- Periodic refresh (30s default)
- Peer discovery via PEX
- NAT traversal fallback
- Connection maintenance loop

### WebSocket Reconnection
- Automatic reconnection with backoff
- Connection quality monitoring
- Pending message queuing
- Graceful degradation

## Implementation Checklist

- [x] Centralized error handler service
- [x] Async error propagation fixes
- [x] Error boundary with exception filters
- [x] WebSocket error handling with context
- [x] Error metrics collection
- [x] Correlation ID system
- [x] User-facing error messages
- [x] Error recovery patterns
- [x] Frontend integration
- [x] Documentation

## Testing Recommendations

1. **Network Failure Tests**
   - Disconnect network during handshake
   - Test reconnection with backoff
   - Verify error metrics update

2. **Error Recovery Tests**
   - Simulate file transfer failure
   - Verify retry logic
   - Check integrity on resume

3. **Performance Tests**
   - High error rate scenarios
   - Verify spike detection
   - Check UI responsiveness

## Migration Guide

### For Existing Code

1. **Replace basic exception handling:**
   ```csharp
   // Before
   catch (Exception ex) {
       _logger.LogError(ex, "Operation failed");
   }

   // After
   catch (Exception ex) {
       _errorHandler?.HandleError(ex, ErrorSeverity.Error, 
           "Component", "Operation", "User message");
   }
   ```

2. **Add correlation IDs:**
   ```csharp
   var correlationId = CorrelationIdManager.GetCurrentCorrelationId();
   _logger.LogInformation("[{CorrelationId}] Message", correlationId);
   ```

3. **Use severity properly:**
   - Warning: Recoverable issue, user may need to act
   - Error: Failed operation, automatic retry possible
   - Critical: System integrity at risk, immediate action needed

## Future Enhancements

1. **Error Prediction**: ML-based anomaly detection
2. **Automated Recovery**: Self-healing components
3. **Remote Diagnostics**: Send diagnostic data on critical errors
4. **A/B Testing**: Error handling strategy comparison
