#!/bin/zsh
# Redraws the interface's pieces with Chrome.
cd ${0:h}; dir=$(mktemp -d)
"/Applications/Google Chrome.app/Contents/MacOS/Google Chrome" --headless=new --user-data-dir=$dir --no-first-run --use-angle=swiftshader --enable-unsafe-swiftshader \
  --hide-scrollbars --default-background-color=00000000 --window-size=2048,1024 --virtual-time-budget=9000 \
  --screenshot=$PWD/../Assets/Strife/Resources/pieces.png file://$PWD/pieces.html 2>&1 | grep written
rm -rf $dir
