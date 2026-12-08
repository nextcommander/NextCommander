# RAR test archives

These RAR files are the test archives of SharpCompress, taken unchanged from
https://github.com/adamhathcock/sharpcompress/tree/master/tests/TestArchives/Archives (7 December 2026): no tool on
the development machines writes RAR, and SharpCompress itself only reads it. The encrypted ones use the password
`test`.

- `Rar4.rar`, `Rar5.rar`: one archive each, RAR 4 and RAR 5.
- `Rar5.solid.rar`: a solid archive (entries decoded front to back).
- `Rar.encrypted_filesOnly.rar`: the files encrypted, the names readable.
- `Rar5.encrypted_filesAndHeader.rar`: the names encrypted too (the password is needed to list it).
- `Rar5.multi.part01.rar` … `part06.rar`: a multi-volume set, new names.
- `Rar.multi.solid.part01.rar` … `part06.rar`: a solid multi-volume set.
- `Rar2.multi.rar`, `.r00` … `.r05`: a multi-volume set, old names.

They are used by `tests/NextCommander.Core.Tests/RarArchiveTests.cs`.

## License

MIT License

Copyright (c) 2014 Adam Hathcock

Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated
documentation files (the "Software"), to deal in the Software without restriction, including without limitation the
rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit
persons to whom the Software is furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all copies or substantial portions of the
Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE
WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR
COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR
OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
