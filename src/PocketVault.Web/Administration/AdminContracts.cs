// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.Administration;

public sealed record AdminLoginRequest(string Login, string Password, string Code);
public sealed record AdminStepUpRequest(string Password, string Code);
