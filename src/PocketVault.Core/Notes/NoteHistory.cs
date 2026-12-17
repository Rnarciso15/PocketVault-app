// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Core.Notes;

/// <summary>O estado de uma nota num instante: o texto (a única verdade) e onde estava o cursor.</summary>
public sealed record NoteSnapshot(string Content, int Block, int SelectionStart, int SelectionLength);

/// <summary>
/// O desfazer/refazer da nota: um passo por autoformatação ou formatação, e um por palavra escrita.
/// </summary>
/// <remarks>
/// <para>O desfazer das caixas de texto de cada bloco não vê mudanças de estrutura (trocar a caixa leva
/// o desfazer consigo), por isso é da nota, sobre o texto Markdown.</para>
///
/// <para>Limitado em passos e caracteres; ao ultrapassar um limite esquece o passo mais antigo.</para>
/// </remarks>
public sealed class NoteHistory
{
    private readonly int _maxSteps;
    private readonly long _maxCharacters;
    private readonly LinkedList<NoteSnapshot> _undo = new();
    private readonly Stack<NoteSnapshot> _redo = new();
    private string? _lastKey;
    private long _characters;

    public NoteHistory(int maxSteps = 200, long maxCharacters = 20_000_000)
    {
        _maxSteps = Math.Max(1, maxSteps);
        _maxCharacters = Math.Max(1, maxCharacters);
    }

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    /// <summary>
    /// Guarda o estado <b>anterior</b> a uma alteração. Alterações seguidas com a mesma chave (escrever no
    /// mesmo bloco) contam como um passo só; uma chave nula (passo estrutural) nunca se junta a nada.
    /// </summary>
    public void Record(NoteSnapshot before, string? coalesceKey)
    {
        ArgumentNullException.ThrowIfNull(before);
        ForgetRedo();
        if (coalesceKey is not null && coalesceKey == _lastKey && _undo.Count > 0) return;

        _undo.AddLast(before);
        _characters += before.Content.Length;
        _lastKey = coalesceKey;
        while (_undo.Count > _maxSteps || (_characters > _maxCharacters && _undo.Count > 1)) DropOldest();
    }

    /// <summary>A próxima alteração começa um passo novo, mesmo no mesmo bloco (fim de palavra, mudança de foco).</summary>
    public void Break() => _lastKey = null;

    /// <summary>Volta um passo. Guarda <paramref name="current"/> para o refazer e devolve o estado a restaurar.</summary>
    public NoteSnapshot? Undo(NoteSnapshot current)
    {
        ArgumentNullException.ThrowIfNull(current);
        if (_undo.Last is null) return null;
        var previous = _undo.Last.Value;
        _undo.RemoveLast();
        _characters -= previous.Content.Length;
        _redo.Push(current);
        _lastKey = null;
        return previous;
    }

    public NoteSnapshot? Redo(NoteSnapshot current)
    {
        ArgumentNullException.ThrowIfNull(current);
        if (_redo.Count == 0) return null;
        var next = _redo.Pop();
        _undo.AddLast(current);
        _characters += current.Content.Length;
        _lastKey = null;
        return next;
    }

    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
        _characters = 0;
        _lastKey = null;
    }

    private void ForgetRedo() => _redo.Clear();

    private void DropOldest()
    {
        if (_undo.First is null) return;
        _characters -= _undo.First.Value.Content.Length;
        _undo.RemoveFirst();
    }
}
