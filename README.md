# Cocorico MD

Cocorico MD es una aplicación portátil para Windows que reúne las skills de tus agentes en una biblioteca. Puedes encontrar una skill pública, revisar qué hace, editar su Markdown y preparar una copia para usarla o compartirla.

## Descargar y empezar

1. Ve a [Releases](https://github.com/Andrypng1/cocorico-md/releases) y descarga el archivo EXE de la versión más reciente.
2. Abre el EXE en Windows. Es una aplicación portátil.
3. En **Inicio**, elige **Nueva skill** para escribir una desde cero o **Importar** para añadir una que ya tengas.
4. Abre la ficha de la skill desde **Biblioteca** para revisarla, editarla, instalarla o exportarla.

## Qué puedes hacer

| Pantalla | Para qué sirve |
| --- | --- |
| **Inicio** | Crear o importar una skill y retomar las que abriste recientemente. |
| **Biblioteca** | Buscar, filtrar y ordenar tus skills. Los iconos indican los agentes donde Cocorico detectó una copia local. |
| **Descubrir** | Explorar tendencias de skills.sh y buscar por nombre o tarea. **Ver skill** revisa su manifiesto de origen e **Importar a Biblioteca** incorpora la carpeta disponible de la skill. |
| **Editor** | Editar el archivo SKILL.md, alternar entre Markdown, vista previa y vista dividida, y buscar o reemplazar texto. Algunas skills ofrecen una demostración ilustrativa. |
| **Pruebas** | Ejecutar un caso con Codex o Claude Code, consultar el historial y comparar versiones. Requiere el CLI del agente configurado. |

### Crear, usar y compartir

Una skill es una carpeta que contiene **SKILL.md** y, cuando hacen falta, scripts, referencias u otros archivos auxiliares. Al crearla, escribe un nombre y una descripción que explique **cuándo usarla**. Añade instrucciones y un ejemplo concreto del resultado esperado.

- **Codex y Claude Code.** En la ficha elige el agente y usa **Instalar en…**. Si ya hay una copia utilizable, la ficha ofrece **Copiar comando**.
- **Claude en la web.** Exporta la skill como ZIP y sigue el proceso de carga de tu cuenta. [Guía de skills en Claude](https://support.claude.com/en/articles/12512180-use-skills-in-claude)
- **ChatGPT en la web.** Si tu espacio cuenta con Skills, prepara la carpeta de la skill y sigue el proceso de carga de ChatGPT. [Guía de skills en ChatGPT](https://help.openai.com/en/articles/20001066-skills-in-chatgpt)
- **Compartir varias.** En Biblioteca, **Exportar ZIP…** permite seleccionar varias skills para empaquetarlas juntas.

### Atajos

| Atajo | Acción |
| --- | --- |
| Ctrl+K | Abrir el selector rápido de skills locales. |
| Ctrl+N | Crear una skill. |
| Ctrl+O | Abrir un archivo SKILL.md. |
| Ctrl+S | Guardar en el editor. |
| Ctrl+F | Buscar y reemplazar en el editor o enfocar la búsqueda de Biblioteca desde otra pantalla. |
| F5 | Actualizar la biblioteca. |

## Datos y conexiones

Cocorico guarda preferencias, borradores recuperables e historial en **%LOCALAPPDATA%\Cocorico MD**. Las skills instaladas se guardan en las carpetas del agente elegido. La edición y la exportación de archivos locales pueden usarse sin conexión. Descubrir consulta skills.sh y GitHub. Las pruebas usan el CLI del agente seleccionado.

El servicio opcional incluido en **skills-catalog/** permite usar la API oficial de skills.sh desde una implementación propia. Consulta [la guía del servicio](skills-catalog/README.md).

## Compilar desde el código fuente

Abre PowerShell en la raíz del repositorio. El proyecto usa WPF, C# 5 y el compilador de .NET Framework de Windows.

~~~powershell
.\build.ps1 -Test -Version 1.18.0.0
.\build.ps1 -Version 1.18.0.0 -Output '.\Cocorico MD 1.18.0.exe'
~~~

Las pruebas usan un catálogo temporal y un agente simulado. Consulta [PRODUCT.md](PRODUCT.md) y [DESIGN.md](DESIGN.md) para conocer la estructura del producto y su interfaz.
