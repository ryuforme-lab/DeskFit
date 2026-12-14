# Changelog / 更新履歴

## v1.5 · Unreleased / 未公開

- DeskFit now follows the Windows display language. It uses Japanese for Japanese Windows and English otherwise. Pick **Auto / 自動**, **日本語** or **English** in Settings and save to switch without restarting. Existing placement and shortcut preferences carry over.
- Windowsの表示言語が日本語なら日本語、それ以外なら英語で起動します。設定の「Language / 言語」で自動・日本語・英語を選んで保存すると、再起動せずに切り替えられます。以前の配置設定とキー割り当ても引き継ぎます。
- Fixed the title-bar button not appearing on windows with a standard title bar on 100% displays.
- 表示倍率100%の画面で、標準的なタイトルバーの窓にボタンが表示されない問題を修正しました。
- Fixed windows placed against the outer edge of the desktop having no left or right resize grip. DeskFit now leaves the same narrow margin there as it does above the taskbar.
- デスクトップの外周に接して配置した窓の左右がつかめない問題を修正しました。タスクバーの上と同じ幅のすき間を空けます。
- Pointing at an edge that a neighbor will follow now shows a small hint next to the pointer, including which key resizes only that window (Shift by default). Turn it off in Settings.
- 隣の窓が連動する境界にカーソルを合わせると、その窓だけを動かすキー（初期設定はShift）を含むヒントをカーソルのそばに表示します。設定でオフにできます。

- When the only window behind the drop is maximized, DeskFit keeps the size of the moved window unless it needs to fit on screen. Scroll during the drag to choose a half or the full work area.
- 移動先に最大化した窓しかないときは、はみ出さない範囲で移動した窓のサイズを維持します。ドラッグ中にホイールを回すと、半分や作業領域いっぱいの配置も選べます。

## Earlier versions / これまでの変更

| Version | English | 日本語 |
| --- | --- | --- |
| [v1.4.2](https://github.com/ryuforme-lab/DeskFit/tree/v1.4.2) | Fixed title-bar button detection in File Explorer and other apps with custom title bars. | エクスプローラーなどでタイトルバーのボタンが表示されない問題を修正しました。 |
| [v1.4.1](https://github.com/ryuforme-lab/DeskFit/tree/v1.4.1) | Added a frosted-glass minimap that adjusts to the background. | 背景の明るさに合わせて変わるグラス風ミニマップに変更しました。 |
| [v1.4](https://github.com/ryuforme-lab/DeskFit/tree/v1.4) | Added the minimap. Open it with the title-bar button or by holding the right mouse button. | タイトルバーのボタンや右ボタンの長押しで開くミニマップを追加しました。 |
| [v1.3.1](https://github.com/ryuforme-lab/DeskFit/tree/v1.3.1) | Kept the bottom resize border above the taskbar on high-DPI displays. | 高DPI画面で窓の下端のサイズ変更枠がタスクバーに隠れる問題を修正しました。 |
| [v1.3](https://github.com/ryuforme-lab/DeskFit/tree/v1.3) | Added shared-edge resizing, optional gap filling and adjustable spacing. | 隣接する窓の連動リサイズ、隙間の補完、余白の設定を追加しました。 |
| [v1.2](https://github.com/ryuforme-lab/DeskFit/tree/v1.2) | Added Undo, mouse-wheel selection, window swapping, settings and launch at sign-in. | 元に戻す、ホイールでの候補選択、窓の交換、設定画面、自動起動を追加しました。 |
| [v1.1](https://github.com/ryuforme-lab/DeskFit/tree/v1.1) | Added same-display placement with Ctrl, drag previews and support for detached browser tabs. | Ctrlでの同一画面内の配置、ドラッグ中のプレビュー、ブラウザから切り離したタブに対応しました。 |
| [v1.0](https://github.com/ryuforme-lab/DeskFit/tree/v1.0) | Drag a window to another display to fit the available space. | モニターをまたいで窓を移動すると空きに合わせて配置する機能を実装しました。 |
