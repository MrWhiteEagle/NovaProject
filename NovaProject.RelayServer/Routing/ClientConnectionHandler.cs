using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NovaProject.Core.Infrastructure.Network;
using NovaProject.RelayServer.Security;
using NovaProject.RelayServer.Storage;

namespace NovaProject.RelayServer.Routing;

public class ClientConnectionHandler(ServerIdentityProvider serverIdentity, RelaySessionRegistry registry, RelayStore store)
{
    public async Task HandleConnectionAsync(WebSocket socket, CancellationToken ct)
    {
        ConnectedClient? authenticatedClient = null;

        try
        {
            //STAGE 1: Receive ClientHello, respond with ServerProof
            var helloEnvelope = await ReceiveEnvelopeAsync(socket, ct);
            if (helloEnvelope?.Type != WirePacketType.ClientHello)
            {
                await socket.CloseAsync(WebSocketCloseStatus.ProtocolError,
                    "Expected ClientHello, socket needs verification first.", ct);
                return;
            }

            var clientHello = JsonSerializer.Deserialize<ClientHelloDto>(helloEnvelope.PayloadJson)!;
            byte[] serverNonce = RandomNumberGenerator.GetBytes(32);
            byte[] serverSignature = serverIdentity.SignChallenge(clientHello.Nonce);

            await SendEnvelopeAsync(socket, WirePacketType.ServerProof,
                new ServerProofDto(serverNonce, serverIdentity.PublicKey, serverSignature), ct);

            //STAGE 2:
            var authEnvelope = await ReceiveEnvelopeAsync(socket, ct);
            if (authEnvelope?.Type != WirePacketType.ClientAuthProof)
            {
                await socket.CloseAsync(WebSocketCloseStatus.ProtocolError,
                    "Expected ClientAuthProof, socket needs verification first.", ct);
                return;
            }

            var clientProof = JsonSerializer.Deserialize<ClientAuthProofDto>(authEnvelope.PayloadJson)!;
            using var clientEcdsa = ECDsa.Create();
            clientEcdsa.ImportSubjectPublicKeyInfo(clientProof.ClientPublicKey, out _);

            if (!clientEcdsa.VerifyData(serverNonce, clientProof.Signature, HashAlgorithmName.SHA256))
            {
                await SendEnvelopeAsync(socket, WirePacketType.ServerAuthAck,
                    new ServerAuthAckDto(clientProof.RequestedUsername, "", false,
                        "Client signature failed verification"), ct);
                await socket.CloseAsync(WebSocketCloseStatus.PolicyViolation, "Authentication failed.", ct);
                return;
            }

            string assignedTag = await store.GetOrAssignTagAsync(
                clientProof.RequestedUsername, clientProof.ClientPublicKey, ct);
            
            authenticatedClient = new ConnectedClient(clientProof.RequestedUsername, assignedTag,
                clientProof.ClientPublicKey, socket);
            registry.RegisterClient(authenticatedClient);

            await SendEnvelopeAsync(socket, WirePacketType.ServerAuthAck,
                new ServerAuthAckDto(authenticatedClient.Username, assignedTag, true), ct);
            
            //Send any pending Messages from db
            var pending = await store.GenPendingMessagesAsync(authenticatedClient.FullHandle, ct);
            foreach (var p in pending)
            {
                var envelopeDto = new RelayEnvelopeDto(
                    p.MessageId,
                    p.SenderHandle,
                    p.RecipientHandle,
                    p.EncryptedPayload,
                    p.CreatedAt);
                await SendEnvelopeAsync(socket, WirePacketType.DirectMessage, envelopeDto, ct);
            }

            //STAGE 3: Message Loop
            while (socket.State == WebSocketState.Open && !ct.IsCancellationRequested)
            {
                var envelope = await ReceiveEnvelopeAsync(socket, ct);
                if (envelope == null) break;

                if (envelope.Type == WirePacketType.DirectMessage)
                {
                    var msg = JsonSerializer.Deserialize<RelayEnvelopeDto>(envelope.PayloadJson);
                    if(msg != null)
                        await RouteOrQueueDirectMessageAsync(authenticatedClient, msg, ct);
                }else if (envelope.Type == WirePacketType.MessageAck)
                {
                    var ack = JsonSerializer.Deserialize<MessageAckDto>(envelope.PayloadJson);
                    if(ack != null)
                        await store.DeletePendingMessageAsync(ack.MessageId, authenticatedClient.FullHandle);
                }
            }
        }
        catch (WebSocketException e)
        {
            Console.WriteLine($"[RELAY] Cancelled processing connection. Socket is closed. {e.Message}");
        }
        catch (Exception e)
        {
            Console.WriteLine(
                $"[RELAY] Encountered an unexpected error while processing client connection: {e}");
        }
        finally
        {
            if (authenticatedClient != null)
            {
                registry.RemoveSession(authenticatedClient.FullHandle);
            }
        }
    }

    private async Task RouteOrQueueDirectMessageAsync(ConnectedClient sender, RelayEnvelopeDto incoming, CancellationToken ct)
    {
        var messageId = string.IsNullOrWhiteSpace(incoming.MessageId) ? Guid.NewGuid().ToString("N") : incoming.MessageId;
        var outbound = incoming with
        {
            MessageId = messageId,
            SenderHandle = sender.FullHandle,
            CreatedAt = DateTimeOffset.UtcNow
        };
        
        await store.EnqueueMessageAsync(new PendingMessageRecord(
            MessageId: outbound.MessageId,
            RecipientHandle: outbound.RecipientHandle,
            SenderHandle: outbound.SenderHandle,
            EncryptedPayload: outbound.EncryptedPayload,
            CreatedAt: outbound.CreatedAt,
            ExpiresAt: outbound.CreatedAt.AddDays(14)
            ), ct);
        
        Console.WriteLine($"[RELAY] {sender.FullHandle} -> {incoming.RecipientHandle}: \"{incoming.EncryptedPayload}\"");
        // if (registry.TryGetRecipient(outbound.RecipientHandle, out var recipient) && recipient?.Socket.State == WebSocketState.Open)
        // {
        //     await SendEnvelopeAsync(recipient.Socket, WirePacketType.DirectMessage, outbound, ct);
        // }
        // else
        // {
        //     Console.WriteLine($"[RELAY] {outbound.RecipientHandle} not found. (FAIL)");
        //     await SendEnvelopeAsync(client.Socket, WirePacketType.DeliveryError,
        //         $"User '{outbound.Recipient}' doesn't exist.", ct);
        // }
        var bounceRecHandle = incoming.RecipientHandle;
        var bounceSenHandle = outbound.SenderHandle;
        var bounce = incoming with
        {
            SenderHandle = bounceRecHandle,
            RecipientHandle = bounceSenHandle,
            CreatedAt = DateTime.UtcNow,
            EncryptedPayload = $"BOUNCED FROM RELAY: {incoming.EncryptedPayload}"
        };
        await SendEnvelopeAsync(sender.Socket, WirePacketType.DirectMessage, bounce, ct);
        Console.WriteLine($"[RELAY] BOUNCED MESSAGE");
    }

    private static async Task SendEnvelopeAsync<T>(WebSocket socket, WirePacketType type, T payload,
        CancellationToken ct)
    {
        var envelope = new WireEnvelope(type, JsonSerializer.Serialize(payload));
        byte[] bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(envelope));
        await socket.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, ct);
    }

    private static async Task<WireEnvelope?> ReceiveEnvelopeAsync(WebSocket socket, CancellationToken ct)
    {
        var buffer = new byte[8192];
        var result = await socket.ReceiveAsync(buffer, ct);
        if (result.MessageType == WebSocketMessageType.Close) return null;

        string json = Encoding.UTF8.GetString(buffer, 0, result.Count);
        return JsonSerializer.Deserialize<WireEnvelope>(json);
    }
}