# Licences tierces

## WinUtil (Chris Titus Tech)

L'ancien mode Maximal d'Unpark (v1.6.0 à v1.6.6, retiré en v1.7.0) reprenait des idées de WinUtil : « Fin de tâche » au clic droit de la barre des tâches, écran bleu détaillé,
télémétrie de PowerShell 7 coupée, Brave allégé, services Windows en manuel. Chaque élément est réécrit en C# dans Unpark
(`src/Unpark.Core/Modes/MaximalSettings.cs`), et chaque valeur est vérifiée à part (documentation de Microsoft, de Brave).
Depuis la v1.7.0, ce code sert seulement à remettre ces anciens réglages comme avant, sauf « Fin de tâche », toujours proposé en option.

Dépôt : https://github.com/ChrisTitusTech/winutil

```
MIT License

Copyright (c) 2022 CT Tech Group LLC

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```
