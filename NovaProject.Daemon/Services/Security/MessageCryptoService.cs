using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NovaProject.Core.Infrastructure.Data.Shared.Crypto;

namespace NovaProject.Daemon.Services.Security;

public sealed class MessageCryptoService
{
    private static readonly byte[] HkdfInfo = Encoding.UTF8.GetBytes("NovaApp.E2EE.v1");

    public string Encrypt(
        string plaintextJson,
        byte[] recipientEcdhPublicKeySpki,
        ECDsa senderSigningKey)
    {
        byte[] plaintextBytes = Encoding.UTF8.GetBytes(plaintextJson);
        
        
        //Fresh sender key pair for message
        using var ephemeralEcdh  = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        byte[] ephemeralPubSpki = ephemeralEcdh.ExportSubjectPublicKeyInfo();

        //Derive shared from pinned public recipient key
        using var recipientEcdh = ECDiffieHellman.Create();
        recipientEcdh.ImportSubjectPublicKeyInfo(recipientEcdhPublicKeySpki, out _);
        
        byte[] sharedSecret = ephemeralEcdh.DeriveRawSecretAgreement(recipientEcdh.PublicKey);
        
        // Derive encryption key
        byte[] aesKey = HKDF.DeriveKey(
            HashAlgorithmName.SHA256,
            ikm: sharedSecret,
            outputLength: 32,
            salt: null,
            info: HkdfInfo
            );
        
        //Encrypt (produce nonce, ciphertext and auth tag
        byte[] nonce = RandomNumberGenerator.GetBytes(AesGcm.NonceByteSizes.MaxSize);
        byte[] ciphertext = new byte[plaintextBytes.Length];
        byte[] tag = new byte[AesGcm.TagByteSizes.MaxSize];

        using (var aes = new AesGcm(aesKey, tag.Length))
        {
            aes.Encrypt(nonce, plaintextBytes, ciphertext, tag);
        }
        
        //Sign bundle with sender Identity key
        byte[] toSign = Concat(ephemeralPubSpki, nonce, ciphertext, tag);
        byte[] signature = senderSigningKey.SignData(toSign, HashAlgorithmName.SHA256);
        
        //Delete keys from memory
        CryptographicOperations.ZeroMemory(sharedSecret);
        CryptographicOperations.ZeroMemory(aesKey);
        
        var payload = new E2EePayloadDto(ephemeralPubSpki, nonce, ciphertext, tag, signature);
        return JsonSerializer.Serialize(payload);
    }

    public string Decrypt(
        string encryptedPayloadJson,
        ECDiffieHellman recipientPrivateEcdhKey,
        byte[] senderPinnedSigningPublicKeySpki)
    {
        var payload = JsonSerializer.Deserialize<E2EePayloadDto>(encryptedPayloadJson)
            ?? throw new CryptographicException("Invalid E2EE payload json.");
        
        //Verify signature
        using var senderEcdsa = ECDsa.Create();
        senderEcdsa.ImportSubjectPublicKeyInfo(senderPinnedSigningPublicKeySpki, out _);
        
        byte[] signedData = Concat(payload.EphemeralPublicKey, payload.Nonce, payload.Ciphertext, payload.Tag);
        if(!senderEcdsa.VerifyData(signedData, payload.Signature, HashAlgorithmName.SHA256))
            throw new CryptographicException("Sender signature verification failed - tampering or key mismatch.");
        
        //Import sender ephemeral public key && re-derive shared secret
        using var ephemeralEcdh = ECDiffieHellman.Create();
        ephemeralEcdh.ImportSubjectPublicKeyInfo(payload.EphemeralPublicKey, out _);
        byte[] sharedSecret = recipientPrivateEcdhKey.DeriveRawSecretAgreement(ephemeralEcdh.PublicKey);
        
        //Derive AES-256 key
        byte[] aesKey = HKDF.DeriveKey(
            HashAlgorithmName.SHA256,
            ikm: sharedSecret,
            outputLength: 32,
            salt: null,
            info: HkdfInfo
            );
        
        //Decrypt and auth with AES-256-GCM
        byte[] plaintextBytes = new byte[payload.Ciphertext.Length];
        using (var aes = new AesGcm(aesKey, payload.Tag.Length))
        {
            aes.Decrypt(payload.Nonce, payload.Ciphertext, payload.Tag, plaintextBytes);
        }
        
        //Wipe shared secret and key from memory
        CryptographicOperations.ZeroMemory(sharedSecret);
        CryptographicOperations.ZeroMemory(aesKey);
        
        return Encoding.UTF8.GetString(plaintextBytes);
    }

    public string ComputeSafetyNumber(byte[] localPublicKey, byte[] remotePublicKey)
    {
        byte[] first = localPublicKey;
        byte[] second = remotePublicKey;
        
        if(localPublicKey.AsSpan().SequenceCompareTo(first) > 0)
            (first, second) = (second, first);
        
        byte[] hash = SHA256.HashData(Concat(first, second));

        var groups = new string[4];
        for (int i = 0; i < 4; i++)
        {
            uint value = BitConverter.ToUInt32(hash, i * 3) & 0x00FFFFFF;
            groups[i] = (value % 100000).ToString("D5");
        }
        
        return string.Join(" ", groups);
    }


    private static byte[] Concat(params byte[][] arrays)
    {
        int total = 0;
        foreach(var arr in arrays) total += arr.Length;

        byte[] result = new byte[total];
        int offset = 0;
        foreach (var arr in arrays)
        {
            Buffer.BlockCopy(arr, 0, result, offset, arr.Length);
            offset += arr.Length;
        }

        return result;
    }
}