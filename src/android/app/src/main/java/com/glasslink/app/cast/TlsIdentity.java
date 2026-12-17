package com.glasslink.app.cast;

import java.io.ByteArrayOutputStream;
import java.math.BigInteger;
import java.nio.charset.StandardCharsets;
import java.security.KeyPair;
import java.security.KeyPairGenerator;
import java.security.KeyStore;
import java.security.PrivateKey;
import java.security.SecureRandom;
import java.security.Signature;
import java.security.cert.Certificate;
import java.security.cert.CertificateFactory;
import java.security.cert.X509Certificate;
import java.security.spec.ECGenParameterSpec;
import java.text.SimpleDateFormat;
import java.util.Date;
import java.util.Locale;
import java.util.TimeZone;
import javax.net.ssl.KeyManagerFactory;
import javax.net.ssl.SSLContext;

/** Builds a fresh self-signed TLS identity in memory; no private key ships inside the APK. */
public final class TlsIdentity {
    private static final byte[] OID_ECDSA_SHA256 = { 0x06, 0x08, 0x2A, (byte) 0x86, 0x48, (byte) 0xCE, 0x3D, 0x04, 0x03, 0x02 };
    private static final byte[] OID_COMMON_NAME = { 0x06, 0x03, 0x55, 0x04, 0x03 };

    private TlsIdentity() {
    }

    public static SSLContext createSelfSignedContext(String commonName) throws Exception {
        KeyPairGenerator generator = KeyPairGenerator.getInstance("EC");
        generator.initialize(new ECGenParameterSpec("secp256r1"), new SecureRandom());
        KeyPair keyPair = generator.generateKeyPair();

        byte[] certBytes = buildCertificate(keyPair, commonName);
        CertificateFactory factory = CertificateFactory.getInstance("X.509");
        X509Certificate certificate = (X509Certificate) factory.generateCertificate(new java.io.ByteArrayInputStream(certBytes));

        char[] password = randomPassword();
        KeyStore keyStore = KeyStore.getInstance("PKCS12");
        keyStore.load(null, password);
        keyStore.setKeyEntry("glasslink", keyPair.getPrivate(), password, new Certificate[] { certificate });

        KeyManagerFactory managers = KeyManagerFactory.getInstance(KeyManagerFactory.getDefaultAlgorithm());
        managers.init(keyStore, password);
        SSLContext context = SSLContext.getInstance("TLS");
        context.init(managers.getKeyManagers(), null, new SecureRandom());
        return context;
    }

    private static byte[] buildCertificate(KeyPair keyPair, String commonName) throws Exception {
        byte[] algorithm = derSequence(OID_ECDSA_SHA256);
        byte[] name = derSequence(derSet(derSequence(concat(OID_COMMON_NAME, derUtf8(commonName)))));

        long now = System.currentTimeMillis();
        byte[] validity = derSequence(derTime(now - 24L * 3600 * 1000), derTime(now + 3650L * 24 * 3600 * 1000));

        byte[] serialBytes = new byte[16];
        new SecureRandom().nextBytes(serialBytes);
        serialBytes[0] &= 0x7F;
        if (serialBytes[0] == 0) {
            serialBytes[0] = 1;
        }

        byte[] tbs = derSequence(
                derInteger(new BigInteger(1, serialBytes)),
                algorithm,
                name,
                validity,
                name,
                keyPair.getPublic().getEncoded());

        Signature signer = Signature.getInstance("SHA256withECDSA");
        signer.initSign(keyPair.getPrivate());
        signer.update(tbs);
        byte[] signature = signer.sign();

        return derSequence(tbs, algorithm, derBitString(signature));
    }

    private static char[] randomPassword() {
        byte[] raw = new byte[24];
        new SecureRandom().nextBytes(raw);
        char[] out = new char[raw.length * 2];
        String hex = "0123456789abcdef";
        for (int i = 0; i < raw.length; i++) {
            out[i * 2] = hex.charAt((raw[i] >> 4) & 0x0F);
            out[i * 2 + 1] = hex.charAt(raw[i] & 0x0F);
        }
        return out;
    }

    private static byte[] derTime(long millis) {
        SimpleDateFormat format = new SimpleDateFormat("yyMMddHHmmss'Z'", Locale.US);
        format.setTimeZone(TimeZone.getTimeZone("UTC"));
        return tagged(0x17, format.format(new Date(millis)).getBytes(StandardCharsets.US_ASCII));
    }

    private static byte[] derUtf8(String value) {
        return tagged(0x0C, value.getBytes(StandardCharsets.UTF_8));
    }

    private static byte[] derInteger(BigInteger value) {
        byte[] bytes = value.toByteArray();
        return tagged(0x02, bytes);
    }

    private static byte[] derBitString(byte[] value) {
        byte[] content = new byte[value.length + 1];
        System.arraycopy(value, 0, content, 1, value.length);
        return tagged(0x03, content);
    }

    private static byte[] derSequence(byte[]... parts) {
        return tagged(0x30, concat(parts));
    }

    private static byte[] derSet(byte[] content) {
        return tagged(0x31, content);
    }

    private static byte[] tagged(int tag, byte[] content) {
        return concat(new byte[] { (byte) tag }, derLength(content.length), content);
    }

    private static byte[] derLength(int length) {
        if (length < 0x80) {
            return new byte[] { (byte) length };
        }
        byte[] full = BigInteger.valueOf(length).toByteArray();
        int offset = full[0] == 0 ? 1 : 0;
        int count = full.length - offset;
        byte[] out = new byte[count + 1];
        out[0] = (byte) (0x80 | count);
        System.arraycopy(full, offset, out, 1, count);
        return out;
    }

    private static byte[] concat(byte[]... parts) {
        ByteArrayOutputStream output = new ByteArrayOutputStream();
        for (byte[] part : parts) {
            output.write(part, 0, part.length);
        }
        return output.toByteArray();
    }
}
