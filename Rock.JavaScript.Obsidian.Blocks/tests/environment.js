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
// Jest's jsdom environment, with a fake clock whose async advance does not wait on the real clock.
//
// jest.advanceTimersByTimeAsync hands control back to the real event loop once per call and once
// per fake timer it fires, so promises settle between timers. The clock yields through
// setImmediate where the page has one and through setTimeout where it does not, and a jsdom page
// has none, so every one of those yields became a real timer. A real timer on Windows waits for
// the next tick of the system clock, about 15 ms, and longer on a busy machine, so a test that
// moves its fake clock through a few hundred timers took seconds of real time and failed on
// jest's 5 s limit whenever the machine was loaded, though nothing it checks depends on real time.
//
// The clock is built here with Node's setImmediate to yield through, which hands control back
// just as fully (every pending promise settles first) without waiting for the system clock. The
// page itself is left as a browser's, with no setImmediate: it is only on the window while the
// clock is made, and while a test's fake timers are installed, as their own stand-in.
const { TestEnvironment } = require("jest-environment-jsdom");

class JsdomEnvironment extends TestEnvironment {
    constructor(config, context) {
        super(config, context);

        const FakeTimers = this.fakeTimersModern.constructor;
        this.fakeTimersModern.dispose();

        this.global.setImmediate = setImmediate;
        this.global.clearImmediate = clearImmediate;
        this.fakeTimersModern = new FakeTimers({ config: config.projectConfig, global: this.global });
        delete this.global.setImmediate;
        delete this.global.clearImmediate;
    }
}

module.exports = JsdomEnvironment;
