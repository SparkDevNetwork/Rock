// <copyright>
// Copyright by the Spark Development Network
//
// Licensed under the Rock Community License (the "License");
// you may not use this file except in compliance with the License.
// You may obtain a copy of the License at
//
// http://www.rockrms.com/license
//
// Unless required by applicable law or agreed to in writing, software
// distributed under the License is distributed on an "AS IS" BASIS,
// WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
// See the License for the specific language governing permissions and
// limitations under the License.
// </copyright>
//
// CodeMirror 6, MIT licensed, the editor chat's message box is built on. Only what the box uses is
// named here, so the rest is left out of the file. Built into Rock like the other vendor libraries,
// so it is served with Rock and cached once per site, and never loaded from a third party at runtime.
export { Annotation, Compartment, EditorState, Prec, RangeSet, StateEffect, StateField, Transaction } from "@codemirror/state";
export { Decoration, EditorView, keymap, runScopeHandlers, WidgetType } from "@codemirror/view";
export { history, invertedEffects, isolateHistory, redo, undo } from "@codemirror/commands";
export type { Extension, Range, TransactionSpec } from "@codemirror/state";
export type { DecorationSet, KeyBinding, ViewUpdate } from "@codemirror/view";
