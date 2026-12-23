namespace NovaProject.Core.Infrastructure.Data.Shared.Crypto;

public record E2EePayloadDto(
    byte[] EphemeralPublicKey,
    byte[] Nonce,
    byte[] Ciphertext,
    byte[] Tag,
    byte[] Signature
    );