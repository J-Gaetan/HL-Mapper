#!/bin/sh
# Refait "Atelier de carte.exe". Il faut llvm-mingw (https://github.com/mstorsjo/llvm-mingw) dans le PATH.
cd "$(dirname "$0")" || exit 1
x86_64-w64-mingw32-windres lanceur.rc -O coff -o lanceur.o &&
x86_64-w64-mingw32-clang -O2 -municode -mwindows -s -static -Wall -o "Atelier de carte.exe" lanceur.c lanceur.o -lshell32 -ladvapi32 -luser32
rm -f lanceur.o
