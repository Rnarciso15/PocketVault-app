// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Fonte única dos resumos legais mostrados no diálogo do rodapé (Termos, Cookies, Privacidade) em PT e EN.
// Um parágrafo é texto ou uma lista de segmentos: texto simples e { text, href } para ligações. Nunca HTML.
// Atualizar a versão (`updated`) quando o texto mudar. As páginas completas (/privacidade/, /termos/, /cookies/) continuam a existir.
export const LEGAL_CONTENT = {
  "pt-PT": {
    "meta": "PocketVault | Informação",
    "close": "Fechar janela",
    "documents": {
      "terms": {
        "title": "Termos e condições",
        "updated": "Versão de 12 de dezembro de 2026",
        "sections": [
          {
            "title": "Quem presta o serviço",
            "paragraphs": [
              "O PocketVault é um projeto académico de cibersegurança, gratuito e de código aberto, mantido por Rodrigo Alexandre Gonçalves Narciso, pessoa singular. Não há subscrições nem funcionalidades pagas."
            ]
          },
          {
            "title": "Aplicação e site",
            "paragraphs": [
              "Instala a aplicação para Windows pela Microsoft Store. Este site apresenta o produto e reúne o suporte e a avaliação."
            ]
          },
          {
            "title": "Cofre local e conta Web",
            "paragraphs": [
              "Podes usar o cofre local sem conta e sem Internet. A conta Web é individual e dá acesso aos serviços Web que estiverem ativos. Não partilhes a tua conta nem as tuas palavras-passe."
            ]
          },
          {
            "title": "As tuas cópias e a recuperação",
            "paragraphs": [
              "Guardas tu a palavra-passe principal e o código de recuperação do cofre. Sem a palavra-passe principal nem esse código, o cofre cifrado não pode ser aberto por ninguém, incluindo o PocketVault. Mantém cópias de segurança num local separado."
            ]
          },
          {
            "title": "Sem garantias",
            "paragraphs": [
              "O PocketVault é fornecido tal como está, como projeto académico, sem garantia de disponibilidade contínua. Os serviços Web podem mudar ou ser desativados. Não é uma auditoria de segurança independente."
            ]
          },
          {
            "title": "Apoio voluntário",
            "paragraphs": [
              "O apoio no Buy Me a Coffee é facultativo, é gerido nessa plataforma e não desbloqueia funcionalidades."
            ]
          },
          {
            "title": "Contacto",
            "paragraphs": [
              [
                "Usa o ",
                {
                  "text": "formulário de suporte",
                  "href": "/support/index.html"
                },
                " ou liga para 962 055 189."
              ]
            ]
          }
        ]
      },
      "cookies": {
        "title": "Cookies",
        "updated": "Versão de 12 de dezembro de 2026",
        "sections": [
          {
            "title": "Preferências do site",
            "paragraphs": [
              "Cada site PocketVault (www, Centro de Ajuda e cofre Web) guarda a tua escolha sobre cookies no armazenamento local do browser, por isso a escolha mantém-se entre páginas do mesmo site. Podes voltar a abrir «Preferências de cookies» no rodapé."
            ]
          },
          {
            "title": "Formulários e conta Web",
            "paragraphs": [
              "Os formulários de suporte e avaliação usam um cookie de segurança para proteger o envio. A conta Web usa cookies de sessão e de segurança."
            ]
          },
          {
            "title": "Sites externos",
            "paragraphs": [
              "Quando abres a Microsoft Store, o Buy Me a Coffee ou o LinkedIn, aplicam-se as regras de cookies dessas plataformas."
            ]
          }
        ]
      },
      "privacy": {
        "title": "Política de privacidade",
        "updated": "Versão de 12 de dezembro de 2026",
        "sections": [
          {
            "title": "Responsável pelo tratamento",
            "paragraphs": [
              [
                "Rodrigo Alexandre Gonçalves Narciso, pessoa singular. Contacto: ",
                {
                  "text": "formulário de suporte",
                  "href": "/support/index.html"
                },
                " (categoria Privacidade ou segurança) ou telefone 962 055 189."
              ]
            ]
          },
          {
            "title": "Cofre local",
            "paragraphs": [
              "No modo local, o cofre cifrado fica no teu computador e o PocketVault não recebe o seu conteúdo. Podes usá-lo sem criar conta."
            ]
          },
          {
            "title": "Conta Web",
            "paragraphs": [
              "A conta usa o teu email para identificação e contacto e guarda um hash da palavra-passe da conta, nunca a palavra-passe em claro, além de dados de sessão e de segurança (verificação em dois passos e passkeys). Se usares a sincronização, o serviço recebe o conteúdo do cofre já cifrado e metadados técnicos, como tipos, tamanhos e datas de alteração. A palavra-passe principal e os dados decifrados ficam no teu dispositivo."
            ]
          },
          {
            "id": "feedback-privacy",
            "title": "Privacidade do feedback e suporte",
            "paragraphs": [
              "As avaliações destinam-se a uso interno. Só a classificação geral é obrigatória e o formulário de avaliação não pede email. No suporte, usamos o email para confirmar a receção e responder ao pedido. A confirmação inclui a referência, sem reproduzir a mensagem.",
              "Guardamos apenas o que escreves nos formulários, mais a versão do aviso de privacidade apresentada. Não recebemos palavras-passe, conteúdo do cofre, identificadores do dispositivo nem a tua conta, e a aplicação não guarda o IP na submissão. As submissões ficam até 365 dias e são eliminadas depois, ou antes se o pedires. As estatísticas usam contagens e médias agregadas, sem reproduzir mensagens, e podem apoiar a documentação académica. São respostas voluntárias: não são pessoas únicas nem representam todos os utilizadores. As notificações por email não incluem o conteúdo integral.",
              [
                "As respostas não são publicadas. Se deste autorização de publicação numa versão anterior e queres retirá-la, usa o ",
                {
                  "text": "formulário de suporte",
                  "href": "/support/index.html"
                },
                "."
              ]
            ]
          },
          {
            "title": "Alojamento",
            "paragraphs": [
              "O site e o serviço Web estão alojados na MonsterASP.NET, que pode registar dados técnicos de acesso segundo as suas próprias regras."
            ]
          },
          {
            "title": "Os teus direitos",
            "paragraphs": [
              [
                "Podes pedir acesso, retificação, apagamento, portabilidade, limitação ou oposição ao tratamento dos teus dados. Podes eliminar a conta Web nas definições da conta. Em Portugal, podes apresentar queixa à ",
                {
                  "text": "CNPD",
                  "href": "https://www.cnpd.pt/"
                },
                "."
              ]
            ]
          }
        ]
      }
    }
  },
  "en": {
    "meta": "PocketVault | Information",
    "close": "Close dialog",
    "documents": {
      "terms": {
        "title": "Terms and conditions",
        "updated": "Version of 12 December 2026",
        "sections": [
          {
            "title": "Who provides the service",
            "paragraphs": [
              "PocketVault is a free, open-source academic cybersecurity project maintained by Rodrigo Alexandre Gonçalves Narciso, a natural person. There are no subscriptions or paid features."
            ]
          },
          {
            "title": "App and website",
            "paragraphs": [
              "Install the Windows app from Microsoft Store. This website introduces the product and hosts support and reviews."
            ]
          },
          {
            "title": "Local vault and web account",
            "paragraphs": [
              "You can use the local vault without an account or an internet connection. An individual web account gives access to the web services enabled for it. Do not share your account or your passwords."
            ]
          },
          {
            "title": "Your backups and recovery",
            "paragraphs": [
              "You keep your main password and the vault recovery code. Without the main password or that code, nobody can open the encrypted vault, including PocketVault. Keep backups in a separate place."
            ]
          },
          {
            "title": "No warranty",
            "paragraphs": [
              "PocketVault is provided as is, as an academic project, with no guarantee of continuous availability. Web services may change or be switched off. It is not an independent security audit."
            ]
          },
          {
            "title": "Voluntary support",
            "paragraphs": [
              "Support through Buy Me a Coffee is optional, is handled on that platform and does not unlock features."
            ]
          },
          {
            "title": "Contact",
            "paragraphs": [
              [
                "Use the ",
                {
                  "text": "support form",
                  "href": "/en/support/index.html"
                },
                " or call +351 962 055 189."
              ]
            ]
          }
        ]
      },
      "cookies": {
        "title": "Cookies",
        "updated": "Version of 12 December 2026",
        "sections": [
          {
            "title": "Website preferences",
            "paragraphs": [
              "Each PocketVault site (www, Help Centre and web vault) saves your cookie choice in your browser’s local storage, so it stays in place across pages of the same site. You can reopen Cookie preferences in the footer."
            ]
          },
          {
            "title": "Forms and web accounts",
            "paragraphs": [
              "The support and feedback forms use a security cookie to protect submissions. Web accounts use session and security cookies."
            ]
          },
          {
            "title": "External websites",
            "paragraphs": [
              "Microsoft Store, Buy Me a Coffee and LinkedIn apply their own cookie policies when you visit them."
            ]
          }
        ]
      },
      "privacy": {
        "title": "Privacy policy",
        "updated": "Version of 12 December 2026",
        "sections": [
          {
            "title": "Data controller",
            "paragraphs": [
              [
                "Rodrigo Alexandre Gonçalves Narciso, a natural person. Contact: the ",
                {
                  "text": "support form",
                  "href": "/en/support/index.html"
                },
                " (Privacy or security category) or phone +351 962 055 189."
              ]
            ]
          },
          {
            "title": "Local vault",
            "paragraphs": [
              "In local mode, the encrypted vault stays on your computer and PocketVault does not receive its content. You can use it without an account."
            ]
          },
          {
            "title": "Web account",
            "paragraphs": [
              "Your account uses your email for identification and contact and stores a hash of the account password, never the password itself, plus session and security data (two-step verification and passkeys). If you use synchronisation, the service receives vault content that is already encrypted and technical metadata, such as types, sizes and modification dates. Your main password and decrypted data stay on your device."
            ]
          },
          {
            "id": "feedback-privacy",
            "title": "Feedback and support privacy",
            "paragraphs": [
              "Feedback is for internal evaluation. Only the overall rating is required and the feedback form does not ask for your email. Support asks for an email address so we can confirm receipt and reply. The confirmation contains your reference without the text of your request.",
              "We only store what you write in the forms, plus the privacy notice version shown. We do not receive passwords, vault content, device identifiers or your account, and the application does not store your IP address with the submission. Submissions are kept for up to 365 days and deleted afterwards, or sooner if you ask. Statistics use aggregated counts and averages without reproducing messages and may support academic documentation. Responses are voluntary: they are not unique people and do not represent all users. Email notifications do not include full message content.",
              [
                "Responses are not published. If you gave permission to publish in an earlier version and want to withdraw it, use the ",
                {
                  "text": "support form",
                  "href": "/en/support/index.html"
                },
                "."
              ]
            ]
          },
          {
            "title": "Hosting",
            "paragraphs": [
              "The website and web service are hosted by MonsterASP.NET, which may record technical access data under its own rules."
            ]
          },
          {
            "title": "Your rights",
            "paragraphs": [
              [
                "You can ask for access, rectification, erasure, portability, restriction or objection. You can delete the web account in the account settings. In Portugal, you can complain to the ",
                {
                  "text": "CNPD",
                  "href": "https://www.cnpd.pt/"
                },
                "."
              ]
            ]
          }
        ]
      }
    }
  }
};
