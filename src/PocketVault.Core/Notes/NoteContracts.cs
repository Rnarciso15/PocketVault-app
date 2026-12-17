// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Core.Notes;

/// <summary>
/// One encrypted note. <paramref name="Content"/> is Markdown.
/// </summary>
/// <remarks>
/// Markdown rather than a WPF <c>FlowDocument</c> or a bespoke JSON tree, because a note is
/// something someone may need to read in ten years with whatever they have to hand. A vault
/// exported to plain text still yields readable notes; a XAML blob would yield an artefact that
/// needs this application, and this version of it, to mean anything.
///
/// The cost is honest and bounded: no arbitrary colours, fonts or nested tables. Headings,
/// lists, emphasis, inline code and fenced code blocks are what the format offers, and what
/// this application supports.
/// </remarks>
public sealed record Note(
    Guid Id,
    string Title,
    string Content,
    string? Category,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc,
    long Revision = 0)
{
    public const int MaximumTitleLength = 200;

    /// <summary>
    /// A note is text a person writes, not a file store. The cap keeps one note within the
    /// same "encrypt it whole, hold it in memory" model the rest of the vault uses; anything
    /// larger belongs in the document vault, which is designed for streaming.
    /// </summary>
    public const int MaximumContentLength = 256 * 1024;

    public void Validate()
    {
        if (Id == Guid.Empty) throw new NoteFormatException("A note needs an identifier.");
        if (string.IsNullOrWhiteSpace(Title)) throw new NoteFormatException("A note needs a title.");
        if (Title.Length > MaximumTitleLength) throw new NoteFormatException("The note title is too long.");
        if (Content is null) throw new NoteFormatException("A note needs content, even if empty.");
        if (Content.Length > MaximumContentLength) throw new NoteFormatException("The note is too long.");
        if (Category is { Length: > 100 }) throw new NoteFormatException("The note folder name is too long.");
        if (Revision < 0) throw new NoteFormatException("The note revision is invalid.");
    }
}

public sealed class NoteFormatException : Exception
{
    public NoteFormatException(string message) : base(message) { }
}
