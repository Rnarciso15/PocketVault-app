// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Documents;

namespace PocketVault.UnitTests;

/// <summary>
/// O que o PocketVault se recusa a entregar ao Windows para executar.
/// </summary>
/// <remarks>
/// Um cofre que faz `ShellExecute` a tudo o que tem lá dentro é um lançador de malware com um
/// cadeado à porta. Guardar um `.exe` é legítimo; abri-lo com um duplo clique dentro da
/// aplicação que o guardou não é.
/// </remarks>
public sealed class ShellExecutePolicyTests
{
    [Theory]
    [InlineData("instalador.exe", ShellExecuteRefusal.Executable)]
    [InlineData("velho.com", ShellExecuteRefusal.Executable)]
    [InlineData("protetor.scr", ShellExecuteRefusal.Executable)]
    [InlineData("biblioteca.dll", ShellExecuteRefusal.Executable)]
    [InlineData("tarefa.bat", ShellExecuteRefusal.Script)]
    [InlineData("tarefa.cmd", ShellExecuteRefusal.Script)]
    [InlineData("guiao.ps1", ShellExecuteRefusal.Script)]
    [InlineData("guiao.vbs", ShellExecuteRefusal.Script)]
    [InlineData("guiao.js", ShellExecuteRefusal.Script)]
    [InlineData("pagina.hta", ShellExecuteRefusal.Script)]
    [InlineData("programa.jar", ShellExecuteRefusal.Script)]
    [InlineData("script.py", ShellExecuteRefusal.Script)]
    [InlineData("pacote.msi", ShellExecuteRefusal.Installer)]
    [InlineData("pacote.appx", ShellExecuteRefusal.Installer)]
    [InlineData("atalho.lnk", ShellExecuteRefusal.Shortcut)]
    [InlineData("sitio.url", ShellExecuteRefusal.Shortcut)]
    [InlineData("chaves.reg", ShellExecuteRefusal.SystemPayload)]
    [InlineData("consola.msc", ShellExecuteRefusal.SystemPayload)]
    [InlineData("painel.cpl", ShellExecuteRefusal.SystemPayload)]
    [InlineData("ajuda.chm", ShellExecuteRefusal.SystemPayload)]
    [InlineData("definicao.settingcontent-ms", ShellExecuteRefusal.SystemPayload)]
    public void DangerousTypesAreRefusedAndClassified(string fileName, ShellExecuteRefusal expected)
    {
        Assert.Equal(expected, ShellExecutePolicy.Classify(fileName));
        Assert.False(ShellExecutePolicy.CanOpenOutside(fileName));
        Assert.NotEqual("", ShellExecutePolicy.Explain(ShellExecutePolicy.Classify(fileName)));
    }

    [Theory]
    [InlineData("contrato.pdf")]
    [InlineData("foto.png")]
    [InlineData("folha.xlsx")]
    [InlineData("carta.docx")]
    [InlineData("notas.txt")]
    [InlineData("arquivo.zip")]
    [InlineData("musica.mp3")]
    public void OrdinaryDocumentsAreAllowed(string fileName)
    {
        Assert.Equal(ShellExecuteRefusal.None, ShellExecutePolicy.Classify(fileName));
        Assert.True(ShellExecutePolicy.CanOpenOutside(fileName));
    }

    [Fact]
    public void TheLastExtensionIsTheOneThatCounts()
    {
        // `relatorio.pdf.exe` é um `.exe`, e é precisamente este o disfarce que a verificação
        // existe para não deixar passar.
        Assert.Equal(ShellExecuteRefusal.Executable, ShellExecutePolicy.Classify("relatorio.pdf.exe"));
        Assert.Equal(ShellExecuteRefusal.Script, ShellExecutePolicy.Classify("factura.docx.js"));
        Assert.Equal(ShellExecuteRefusal.None, ShellExecutePolicy.Classify("instalador.exe.pdf"));
    }

    [Fact]
    public void TheCheckIsCaseInsensitive()
    {
        Assert.Equal(ShellExecuteRefusal.Executable, ShellExecutePolicy.Classify("VIRUS.EXE"));
        Assert.Equal(ShellExecuteRefusal.Script, ShellExecutePolicy.Classify("Tarefa.Cmd"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("semextensao")]
    [InlineData("ficheiro.")]
    public void SomethingWithoutAUsableExtensionIsRefusedAsUnknown(string? fileName)
    {
        // Sem extensão o shell não sabe o que fazer, e adivinhar por nós seria decidir em nome
        // do sistema operativo numa matéria em que ele é a autoridade.
        Assert.Equal(ShellExecuteRefusal.Unknown, ShellExecutePolicy.Classify(fileName));
        Assert.False(ShellExecutePolicy.CanOpenOutside(fileName));
    }

    [Fact]
    public void TrailingSpacesDoNotSmuggleAnExtensionPast()
    {
        // O Windows ignora espaços finais ao resolver o nome; a verificação também tem de os
        // ignorar, senão «virus.exe » passaria por um nome sem extensão conhecida.
        Assert.Equal(ShellExecuteRefusal.Executable, ShellExecutePolicy.Classify("virus.exe "));
    }
}
