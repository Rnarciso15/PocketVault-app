// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso

namespace PocketVault.Web.Application.Email;

public enum AccountEmailKind { Verify, Reset, PasswordChanged, VerifyNewAddress, AddressChangeRequested, AddressChanged, BetaInvite, Activated, Deleted, Support, SupportReceipt }

public static class PocketVaultEmailCopy
{
    public static EmailTemplate Render(AccountEmailKind kind, EmailLanguage language, string? url = null,
        TimeSpan? lifetime = null, Guid? reference = null)
    {
        var en = language == EmailLanguage.English;
        var hello = en ? "Hello," : "Olá,";
        var noAction = en ? "If you made this change, you don’t need to do anything." : "Se foste tu a fazer esta alteração, não precisas de fazer mais nada.";
        EmailTemplate Link(string subject, string heading, string copy, string button, string renewal,
            string? validity = null, string? note = null) =>
            EmailTemplates.AccountAction(subject, hello, copy, url ?? throw new ArgumentNullException(nameof(url)),
                button, lifetime ?? throw new ArgumentNullException(nameof(lifetime)), renewal, language, validity, heading, note);

        EmailTemplate Alert(string subject, string heading, string copy, string next) =>
            EmailTemplates.SecurityNotice(subject, $"{copy}\n\n{next}", language, heading: heading);

        return kind switch
        {
            AccountEmailKind.Verify => Link(
                en ? "Confirm your PocketVault email address" : "Confirma o teu email no PocketVault",
                en ? "Confirm your email" : "Confirma o teu email",
                en ? "Confirm the email address for your PocketVault account using the button below." : "Falta apenas um passo. Usa o botão abaixo para confirmares o endereço de email da tua conta PocketVault.",
                en ? "Confirm email" : "Confirmar email",
                en ? "If the link expires, sign in again to request a new confirmation email." : "Se a ligação expirar, volta a iniciar sessão para pedires um novo email de confirmação."),
            AccountEmailKind.Reset => Link(
                en ? "Reset your PocketVault password" : "Redefine a tua password do PocketVault",
                en ? "Reset your password" : "Redefine a tua password",
                en ? "We received a request to reset the password you use to sign in to PocketVault." : "Recebemos um pedido para redefinir a password de acesso à tua conta PocketVault.",
                en ? "Reset password" : "Redefinir password",
                en ? "If the link expires, request another from the password recovery page." : "Se a ligação expirar, pede outra na página de recuperação da password.",
                note: en ? "This only changes your account password. It cannot change or recover your vault master password or vault key." : "Esta alteração afeta apenas a password da conta. Este processo não altera nem recupera a password principal ou a chave do teu cofre."),
            AccountEmailKind.PasswordChanged => Alert(
                en ? "Your PocketVault password was changed" : "A tua password do PocketVault foi alterada",
                en ? "Password changed" : "Password alterada",
                en ? "The password you use to sign in to PocketVault has changed." : "A tua password de acesso ao PocketVault foi alterada.", noAction),
            AccountEmailKind.VerifyNewAddress => Link(
                en ? "Confirm your new email address" : "Confirma o teu novo endereço de email",
                en ? "Confirm your new email" : "Confirma o novo email",
                en ? "We received a request to change your PocketVault email address. Confirm you have access to this inbox to complete the change." : "Recebemos um pedido para alterar o email da tua conta PocketVault. Confirma que tens acesso a este endereço para concluíres a alteração.",
                en ? "Confirm new email" : "Confirmar novo email",
                en ? "If the link expires, sign in and request the change again." : "Se a ligação expirar, inicia sessão e volta a pedir a alteração."),
            AccountEmailKind.AddressChangeRequested => Alert(
                en ? "A change to your email address was requested" : "Foi solicitada uma alteração ao teu email",
                en ? "Email address change requested" : "Pedido de alteração de email",
                en ? "We received a request to change the email address for your PocketVault account." : "Recebemos um pedido para alterar o endereço de email da tua conta PocketVault.",
                en ? "If you made this request, follow the instructions sent to your new address." : "Se reconheces este pedido, segue as instruções enviadas para o novo endereço."),
            AccountEmailKind.AddressChanged => Alert(
                en ? "Your PocketVault email address was changed" : "O email da tua conta PocketVault foi alterado",
                en ? "Email address changed" : "Endereço de email alterado",
                en ? "The email address linked to your PocketVault account has changed." : "O endereço de email associado à tua conta PocketVault foi alterado.", noAction),
            AccountEmailKind.BetaInvite => Link(
                en ? "Your invitation to PocketVault" : "Convite para o PocketVault",
                en ? "Your PocketVault invitation" : "O teu convite para o PocketVault",
                en ? "You’ve been invited to PocketVault. Use the button below to create your account." : "Recebeste um convite para o PocketVault. Usa o botão abaixo para criares a tua conta.",
                en ? "Create my account" : "Criar a minha conta",
                en ? "Ask whoever invited you for a new invitation if this one expires." : "Se o convite expirar, pede outro a quem te convidou.", InviteValidity(lifetime, en)),
            AccountEmailKind.Activated => EmailTemplates.Compose(
                en ? "Your PocketVault account is active" : "A tua conta PocketVault está ativa",
                en ? "Your account is ready" : "A tua conta está pronta", language,
                [hello, en ? "You can now use PocketVault." : "Já podes utilizar o PocketVault."],
                "https://pocketvault.pt/entrar", en ? "Open PocketVault" : "Aceder ao PocketVault",
                [en ? "PocketVault is free." : "O PocketVault é gratuito."]),
            AccountEmailKind.Deleted => EmailTemplates.SecurityNotice(
                en ? "Your PocketVault account was deleted" : "A tua conta PocketVault foi eliminada",
                en ? "Your account, encrypted vault and documents stored on the server were deleted. Some copies may remain in backups until their retention period ends. The deletion cannot be reversed." : "A tua conta, o cofre cifrado e os documentos guardados no servidor foram eliminados. Podem existir cópias em backups até ao fim do período de retenção. A eliminação é irreversível.",
                language, SecurityNoticeAdvice.ReplyToThisMessage, en ? "Account deleted" : "Conta eliminada"),
            AccountEmailKind.Support => EmailTemplates.Compose(en ? "PocketVault: new support request" : "PocketVault: novo pedido de suporte",
                en ? "New support request" : "Novo pedido de suporte", language,
                [en ? "A new support request was received through PocketVault." : "Foi recebido um novo pedido de suporte através do PocketVault."],
                "https://pocketvault.pt/admin", en ? "Open admin dashboard" : "Abrir painel administrativo",
                [en ? $"Request reference: {reference:D}" : $"Referência do pedido: {reference:D}"]),
            AccountEmailKind.SupportReceipt => EmailTemplates.Compose(
                en ? "We received your PocketVault support request" : "Recebemos o teu pedido de suporte ao PocketVault",
                en ? "Support request received" : "Pedido de suporte recebido", language,
                [hello, en ? "We received your request. Keep this reference if you need to contact us about it."
                           : "Recebemos o teu pedido. Guarda esta referência se precisares de falar connosco sobre ele.",
                    en ? $"Request reference: {reference:D}" : $"Referência do pedido: {reference:D}"]),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
    }

    private static string? InviteValidity(TimeSpan? lifetime, bool english) =>
        lifetime is { TotalDays: > 0 } duration && duration.TotalDays % 1 == 0
            ? english
                ? $"This invitation is valid for {(int)duration.TotalDays} days and can only be used once."
                : $"Este convite é válido durante {(int)duration.TotalDays} dias e só pode ser utilizado uma vez."
            : null;

}
