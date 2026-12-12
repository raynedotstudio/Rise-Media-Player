using System;
using System.IO;
using System.Security.Cryptography;

// Usage: SignTool <base64 PKCS#8 private key> <file to sign>
// Prints the base64 RSA-SHA256 PKCS#1 v1.5 signature of the file's bytes.
var privateKey = Convert.FromBase64String(args[0]);
var data = File.ReadAllBytes(args[1]);

using var rsa = RSA.Create();
rsa.ImportPkcs8PrivateKey(privateKey, out _);
var signature = rsa.SignData(data, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
Console.Write(Convert.ToBase64String(signature));
