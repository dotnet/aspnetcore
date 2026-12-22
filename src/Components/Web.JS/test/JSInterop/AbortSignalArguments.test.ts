/**
 * @jest-environment node
 */
// Node, not jsdom: jsdom has no AbortSignal.any, and Node implements it as the DOM standard does.
import "./NodeDomStubs";
import { expect, jest } from "@jest/globals";
import { collect } from "./FakeFinalizationRegistry";
import * as DotNet from "../../src/JSInterop/Microsoft.JSInterop";

interface SentCall {
    callId: number;
    methodIdentifier: string;
    argsJson: string;
}

let sent: SentCall[] = [];
const dotNetCallDispatcher: DotNet.DotNetCallDispatcher = {
    beginInvokeDotNetFromJS: function (callId: number, assemblyName: string | null, methodIdentifier: string, dotNetObjectId: number | null, argsJson: string): void {
        sent.push({ callId, methodIdentifier, argsJson });
    },
    sendByteArray: function (_id: number, _data: Uint8Array): void { },
    endInvokeJSFromDotNet: function (_callId: number, _succeeded: boolean, _resultOrError: any): void { },
};
const dispatcher: DotNet.ICallDispatcher = DotNet.attachDispatcher(dotNetCallDispatcher);

const flush = () => new Promise(resolve => setTimeout(resolve, 0));
const messages = (methodIdentifier: string) => sent.filter(call => call.methodIdentifier === methodIdentifier);

function callWith(signal: AbortSignal): SentCall {
    dispatcher.invokeDotNetStaticMethodAsync("App", "Receive", signal).catch(() => { });
    return sent[sent.length - 1];
}

function complete(call: SentCall, success = true): void {
    dispatcher.endInvokeDotNetFromJS(String(call.callId), success, success ? "null" : "failure");
}

describe("AbortSignal arguments", () => {
    beforeEach(() => {
        sent = [];
    });

    test("Every signal is written with its id and state, and an aborted signal keeps its id", () => {
        const controller = new AbortController();
        const first = JSON.parse(callWith(controller.signal).argsJson)[0];
        controller.abort();
        const second = JSON.parse(callWith(controller.signal).argsJson)[0];

        expect(first.__abortSignal).toBeGreaterThan(0);
        expect(first).toEqual({ __abortSignal: first.__abortSignal, aborted: false });
        expect(second).toEqual({ __abortSignal: first.__abortSignal, aborted: true });
    });

    test("A signal first seen already aborted gets an id too", () => {
        const controller = new AbortController();
        controller.abort();
        const written = JSON.parse(callWith(controller.signal).argsJson)[0];

        expect(written.__abortSignal).toBeGreaterThan(0);
        expect(written).toEqual({ __abortSignal: written.__abortSignal, aborted: true });
    });

    test("Release waits until every call that carried the signal has completed", async () => {
        const signal = new AbortController().signal;
        const first = callWith(signal);
        const second = callWith(signal);
        const id = JSON.parse(first.argsJson)[0].__abortSignal;

        collect(signal);
        await flush();
        expect(messages("__AbortSignalReleased")).toHaveLength(0);

        complete(first);
        await flush();
        expect(messages("__AbortSignalReleased")).toHaveLength(0);

        complete(second, false);
        await flush();
        expect(messages("__AbortSignalReleased")).toEqual([{ callId: 0, methodIdentifier: "__AbortSignalReleased", argsJson: `[${id}]` }]);
    });

    test("Abort is an acknowledged call, and release waits for the acknowledgment", async () => {
        const controller = new AbortController();
        const call = callWith(controller.signal);
        const id = JSON.parse(call.argsJson)[0].__abortSignal;
        complete(call);

        controller.abort();
        await flush();
        const aborts = messages("__AbortSignalAborted");
        expect(aborts).toHaveLength(1);
        expect(aborts[0].callId).toBeGreaterThan(0);
        expect(aborts[0].argsJson).toBe(`[${id}]`);

        collect(controller.signal);
        await flush();
        expect(messages("__AbortSignalReleased")).toHaveLength(0);

        complete(aborts[0]);
        await flush();
        expect(messages("__AbortSignalReleased")).toHaveLength(1);
    });

    test("A failed abort acknowledgment is logged and still lets release go", async () => {
        const error = jest.spyOn(console, "error").mockImplementation(() => { });
        try {
            const controller = new AbortController();
            complete(callWith(controller.signal));
            controller.abort();
            await flush();
            collect(controller.signal);

            complete(messages("__AbortSignalAborted")[0], false);
            await flush();
            expect(error).toHaveBeenCalled();
            expect(messages("__AbortSignalReleased")).toHaveLength(1);
        } finally {
            error.mockRestore();
        }
    });

    test.each([["normal"], ["capture"]])("An earlier %s abort listener that stops the event does not keep the abort from .NET", async (kind) => {
        const controller = new AbortController();
        controller.signal.addEventListener("abort", event => event.stopImmediatePropagation(), { capture: kind === "capture" });
        const id = JSON.parse(callWith(controller.signal).argsJson)[0].__abortSignal;

        controller.abort();
        await flush();
        expect(messages("__AbortSignalAborted").map(call => call.argsJson)).toEqual([`[${id}]`]);
    });

    test("A signal that AbortSignal.any() rejects fails every call, so it is never sent as a signal that cannot abort", async () => {
        // A forwarding Proxy passes instanceof AbortSignal, but AbortSignal.any() needs a real signal.
        const signal = new AbortController().signal;
        const proxy = new Proxy(signal, {
            get: (target, key) => {
                const value = Reflect.get(target, key, target);
                return typeof value === "function" ? value.bind(target) : value;
            },
        });

        await expect(dispatcher.invokeDotNetStaticMethodAsync("App", "Receive", proxy)).rejects.toThrow();
        await expect(dispatcher.invokeDotNetStaticMethodAsync("App", "Receive", proxy)).rejects.toThrow();
        expect(messages("Receive")).toHaveLength(0);
    });

    test("Once the signal is collected, an abort no longer reaches .NET", async () => {
        const controller = new AbortController();
        complete(callWith(controller.signal));

        // A real signal cannot abort after it is collected; WebKit keeps the dependent signal and its listener alive.
        collect(controller.signal);
        controller.abort();
        await flush();
        expect(messages("__AbortSignalAborted")).toHaveLength(0);
    });

    test.each([["call first"], ["abort first"]])("Release waits for both the call reply and the abort reply (%s)", async (order) => {
        const controller = new AbortController();
        const call = callWith(controller.signal);
        controller.abort();
        await flush();
        const abort = messages("__AbortSignalAborted")[0];
        collect(controller.signal);

        complete(order === "call first" ? call : abort);
        await flush();
        expect(messages("__AbortSignalReleased")).toHaveLength(0);

        complete(order === "call first" ? abort : call);
        await flush();
        expect(messages("__AbortSignalReleased")).toHaveLength(1);
    });

    test("A reply that cannot be revived fails the call and still ends its hold on the signal", async () => {
        const signal = new AbortController().signal;
        const call = callWith(signal);

        dispatcher.endInvokeDotNetFromJS(String(call.callId), true, "not json");
        collect(signal);
        await flush();
        expect(messages("__AbortSignalReleased")).toHaveLength(1);
    });

    test("A failed nested serialization on another dispatcher fails the outer call instead of lending it that dispatcher", async () => {
        const other = DotNet.attachDispatcher({
            beginInvokeDotNetFromJS: function (_callId: number, _assemblyName: string | null, _methodIdentifier: string, _dotNetObjectId: number | null, _argsJson: string): void { },
            sendByteArray: function (_id: number, _data: Uint8Array): void { },
            endInvokeJSFromDotNet: function (_callId: number, _succeeded: boolean, _resultOrError: any): void { },
        });
        const nested = {
            get value() {
                other.invokeDotNetStaticMethodAsync("App", "Nested", { toJSON() { throw new Error("nested failure"); } }).catch(() => { });
                return 1;
            },
        };

        await expect(dispatcher.invokeDotNetStaticMethodAsync("App", "Outer", nested, new AbortController().signal)).rejects.toThrow();
        expect(messages("Outer")).toHaveLength(0);
    });

    test("A nested call between byte arrays fails the outer call instead of reusing a byte array id", async () => {
        const nested = {
            get value() {
                dispatcher.invokeDotNetStaticMethodAsync("App", "Nested", 1).catch(() => { });
                return 1;
            },
        };

        await expect(dispatcher.invokeDotNetStaticMethodAsync("App", "Outer", new Uint8Array([1]), nested, new Uint8Array([2]))).rejects.toThrow();
        expect(messages("Outer")).toHaveLength(0);
    });

    test("A call that completes before beginInvokeDotNetFromJS returns is counted", async () => {
        const inlineSent: SentCall[] = [];
        const inlineDispatcher: DotNet.ICallDispatcher = DotNet.attachDispatcher({
            beginInvokeDotNetFromJS: function (callId: number, assemblyName: string | null, methodIdentifier: string, dotNetObjectId: number | null, argsJson: string): void {
                inlineSent.push({ callId, methodIdentifier, argsJson });
                if (methodIdentifier === "Receive") {
                    inlineDispatcher.endInvokeDotNetFromJS(String(callId), true, "null");
                }
            },
            sendByteArray: function (_id: number, _data: Uint8Array): void { },
            endInvokeJSFromDotNet: function (_callId: number, _succeeded: boolean, _resultOrError: any): void { },
        });
        const signal = new AbortController().signal;
        await inlineDispatcher.invokeDotNetStaticMethodAsync("App", "Receive", signal);

        collect(signal);
        await flush();
        expect(inlineSent.filter(call => call.methodIdentifier === "__AbortSignalReleased")).toHaveLength(1);
    });

    test("A signal in a synchronous result is written with its id and is not held, as .NET reads it before returning", async () => {
        const signal = new AbortController().signal;
        const objectId = DotNet.createJSObjectReference({ getSignal: () => signal })["__jsObjectId"];

        const resultJson = dispatcher.invokeJSFromDotNet("getSignal", "[]", DotNet.JSCallResultType.Default, objectId, DotNet.JSCallType.FunctionCall)!;
        const id = JSON.parse(resultJson).__abortSignal;
        expect(JSON.parse(resultJson)).toEqual({ __abortSignal: id, aborted: false });

        collect(signal);
        await flush();
        expect(messages("__AbortSignalReleased")).toEqual([{ callId: 0, methodIdentifier: "__AbortSignalReleased", argsJson: `[${id}]` }]);
    });

    test("Release waits until .NET has read the asynchronous result that carried the signal", async () => {
        const results: string[] = [];
        const resultSent: SentCall[] = [];
        const resultDispatcher: DotNet.ICallDispatcher = DotNet.attachDispatcher({
            beginInvokeDotNetFromJS: function (callId: number, assemblyName: string | null, methodIdentifier: string, dotNetObjectId: number | null, argsJson: string): void {
                resultSent.push({ callId, methodIdentifier, argsJson });
            },
            sendByteArray: function (_id: number, _data: Uint8Array): void { },
            endInvokeJSFromDotNet: function (callId: number, succeeded: boolean, resultOrError: any): void {
                results.push(resultOrError);
            },
        });
        const signal = new AbortController().signal;
        const objectId = DotNet.createJSObjectReference({ getSignal: () => signal })["__jsObjectId"];

        await resultDispatcher.beginInvokeJSFromDotNet(7, "getSignal", "[]", DotNet.JSCallResultType.Default, objectId, DotNet.JSCallType.FunctionCall);
        const id = JSON.parse(results[0])[2].__abortSignal;
        expect(id).toBeGreaterThan(0);

        collect(signal);
        await flush();
        expect(resultSent.filter(call => call.methodIdentifier === "__AbortSignalReleased")).toHaveLength(0);

        // .NET tells JS with a one-way message that it has read the result of call 7.
        await resultDispatcher.beginInvokeJSFromDotNet(0, "__AbortSignalResultRead", "[7]", DotNet.JSCallResultType.JSVoidResult, 0, DotNet.JSCallType.FunctionCall);
        await flush();
        expect(resultSent.filter(call => call.methodIdentifier === "__AbortSignalReleased")).toEqual([{ callId: 0, methodIdentifier: "__AbortSignalReleased", argsJson: `[${id}]` }]);
    });

    test("A result that .NET reads before endInvokeJSFromDotNet returns is counted", async () => {
        const resultSent: SentCall[] = [];
        const inlineDispatcher: DotNet.ICallDispatcher = DotNet.attachDispatcher({
            beginInvokeDotNetFromJS: function (callId: number, assemblyName: string | null, methodIdentifier: string, dotNetObjectId: number | null, argsJson: string): void {
                resultSent.push({ callId, methodIdentifier, argsJson });
            },
            sendByteArray: function (_id: number, _data: Uint8Array): void { },
            endInvokeJSFromDotNet: function (callId: number, _succeeded: boolean, _resultOrError: any): void {
                inlineDispatcher.beginInvokeJSFromDotNet(0, "__AbortSignalResultRead", `[${callId}]`, DotNet.JSCallResultType.JSVoidResult, 0, DotNet.JSCallType.FunctionCall);
            },
        });
        const signal = new AbortController().signal;
        const objectId = DotNet.createJSObjectReference({ getSignal: () => signal })["__jsObjectId"];
        await inlineDispatcher.beginInvokeJSFromDotNet(8, "getSignal", "[]", DotNet.JSCallResultType.Default, objectId, DotNet.JSCallType.FunctionCall);

        collect(signal);
        await flush();
        expect(resultSent.filter(call => call.methodIdentifier === "__AbortSignalReleased")).toHaveLength(1);
    });

    test("A result that fails to be sent ends its hold, as .NET never reads it", async () => {
        const resultSent: SentCall[] = [];
        let failSuccess = true;
        const failingDispatcher: DotNet.ICallDispatcher = DotNet.attachDispatcher({
            beginInvokeDotNetFromJS: function (callId: number, assemblyName: string | null, methodIdentifier: string, dotNetObjectId: number | null, argsJson: string): void {
                resultSent.push({ callId, methodIdentifier, argsJson });
            },
            sendByteArray: function (_id: number, _data: Uint8Array): void { },
            endInvokeJSFromDotNet: function (callId: number, succeeded: boolean, _resultOrError: any): void {
                if (succeeded && failSuccess) {
                    failSuccess = false;
                    throw new Error("send failure");
                }
            },
        });
        const signal = new AbortController().signal;
        const objectId = DotNet.createJSObjectReference({ getSignal: () => signal })["__jsObjectId"];
        await failingDispatcher.beginInvokeJSFromDotNet(9, "getSignal", "[]", DotNet.JSCallResultType.Default, objectId, DotNet.JSCallType.FunctionCall);

        collect(signal);
        await flush();
        expect(resultSent.filter(call => call.methodIdentifier === "__AbortSignalReleased")).toHaveLength(1);
    });

    test("A result read message for a result without signals is ignored", async () => {
        await dispatcher.beginInvokeJSFromDotNet(0, "__AbortSignalResultRead", "[404]", DotNet.JSCallResultType.JSVoidResult, 0, DotNet.JSCallType.FunctionCall);
        expect(sent).toEqual([]);
    });
});
