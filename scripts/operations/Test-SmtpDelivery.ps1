# SPDX-License-Identifier: AGPL-3.0-only
# Copyright (c) 2026 Rodrigo Narciso
<#
.SYNOPSIS
    Teste real de envio SMTP (STARTTLS) a partir de notifications@ para uma caixa de teste autorizada.
.DESCRIPTION
    Compatível com Windows PowerShell 5.1. A palavra-passe é pedida como SecureString e nunca é escrita
    em ficheiros, logs, argumentos de linha de comandos nem no ecrã. A validação do certificado do servidor
    e o TLS 1.2+ ficam ativos. Só envia para o destinatário indicado (por omissão a caixa de teste do proprietário)
    e imprime apenas o resultado e um identificador de correlação, nunca credenciais.
    A aceitação pelo servidor SMTP NÃO prova a entrega: confirme a receção na caixa de destino e os
    cabeçalhos Authentication-Results (SPF, DKIM, DMARC).
#>
param(
    [string]$SmtpHost = 'mail2516.mailasp.net',
    [int]$Port = 587,
    [string]$From = 'notifications@pocketvault.pt',
    [string]$ReplyTo = 'support@pocketvault.pt',
    [Parameter(Mandatory = $true)][string]$To,
    [int]$TimeoutSeconds = 20
)

$ErrorActionPreference = 'Stop'
if ($Port -ne 587) { throw 'O contrato da aplicação exige a porta 587 com STARTTLS.' }
if ($To -notmatch '^[^@\s<>",;]+@[^@\s<>",;]+\.[^@\s<>",;]+$') { throw 'Destinatário inválido.' }

[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$secure = Read-Host -AsSecureString "Palavra-passe SMTP de $From (não aparece no ecrã)"
$bstr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
$correlation = [Guid]::NewGuid().ToString('N').Substring(0, 12)
$client = $null
$message = $null
try {
    $plain = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstr)
    $client = New-Object Net.Mail.SmtpClient($SmtpHost, $Port)
    $client.EnableSsl = $true          # STARTTLS; o certificado do servidor é validado pelo sistema
    $client.Timeout = $TimeoutSeconds * 1000
    $client.UseDefaultCredentials = $false
    $client.Credentials = New-Object Net.NetworkCredential($From, $plain)

    $message = New-Object Net.Mail.MailMessage
    $message.From = New-Object Net.Mail.MailAddress($From, 'PocketVault')
    $message.To.Add($To)
    $message.ReplyToList.Add($ReplyTo)
    $message.Subject = "PocketVault: teste de entrega $correlation"
    $message.Body = "Mensagem de teste automática do PocketVault (identificador $correlation). Não responda. Confirma que o SMTP autenticado, o remetente e o Reply-To funcionam."
    $message.IsBodyHtml = $false
    $client.Send($message)
    Write-Host "SMTP aceitou a mensagem (identificador $correlation). Confirme agora a RECEÇÃO em $To e os cabeçalhos SPF/DKIM/DMARC."
}
catch {
    Write-Host "Falhou o envio SMTP: $($_.Exception.GetType().Name). Detalhe omitido para não expor credenciais; verifique host, porta, utilizador e palavra-passe."
    exit 1
}
finally {
    if ($message) { $message.Dispose() }
    if ($client) { $client.Dispose() }
    [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr)
    Remove-Variable plain, secure, bstr -ErrorAction SilentlyContinue
}
