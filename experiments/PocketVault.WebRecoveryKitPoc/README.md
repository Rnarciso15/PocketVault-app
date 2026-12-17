# PoC — kit de recuperação obrigatório na Web (ADR-0103, proposta)

Prova de conceito **isolada**: não faz parte de `PocketVault.slnx`, não altera o formato real do cofre nem rotas de produção, não toca em dados reais. Usa bases **LocalDB descartáveis** (`(localdb)\MSSQLLocalDB`, criadas e apagadas por teste) e dados sintéticos.

- `PocClient` — o «browser»: toda a criptografia (reutiliza PVKR v1, PVLT v2, AES-GCM e Argon2id já existentes).
- `PocSqlServer` — o servidor: só vê texto cifrado, metadados públicos e o verificador SHA-256 do token; DDL legado + migração aditiva + reversão.
- `Protocol.cs` — DTOs e a prova de posse (HKDF-SHA256 → token → SHA-256), **proposta sujeita a revisão criptográfica**.
- `TestSupport.cs` — base descartável, gravador de fronteira e pesquisador de segredos.

```powershell
dotnet test experiments/PocketVault.WebRecoveryKitPoc -c Release -m:1
```

Limites: ver ADR-0103 §15. Não é código de produção nem JavaScript; não prova interoperabilidade C#↔JS nem comportamento HTTP/sync.
