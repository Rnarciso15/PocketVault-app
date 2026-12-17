// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Application.Privacy;

/// <summary>
/// A escolha «mostrar os logos dos sites» (ADR-0084, ponto 4). Desligada por omissão: só passa a ligada quando o
/// utilizador a escolhe. Hoje só guarda a definição, por dispositivo; não há descarga de logos e nada aqui toca na rede
/// nem no cofre. Falhas de leitura contam como «desligada»; uma falha de escrita é do chamador, que a mostra.
/// </summary>
public interface ISiteLogosPreferenceStore
{
    bool Load();
    void Save(bool enabled);
}
