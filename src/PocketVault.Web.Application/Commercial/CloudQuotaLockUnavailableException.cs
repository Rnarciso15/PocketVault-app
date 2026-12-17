// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.Application.Commercial;

/// <summary>
/// O lock por conta da quota não foi obtido a tempo (outra operação da mesma conta o mantém). É uma indisponibilidade
/// transitória — HTTP 503, repetível —, nunca uma resposta de negócio como «quota excedida» (413) ou «conflito» (409),
/// que a chave de idempotência guardaria e repetiria durante 24 horas.
/// </summary>
public sealed class CloudQuotaLockUnavailableException() : Exception("The account quota lock could not be acquired in time.");
