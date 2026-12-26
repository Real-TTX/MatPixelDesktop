// Written by probe/gl.mjs.
using System.Runtime.InteropServices;
using System.Text;

namespace NativeCanvas.Core;

/// <summary>The part of OpenGL (ES 3.0 on Windows, 4.1 on a Mac) the canvas needs.</summary>
public sealed unsafe class Gl
{
    private readonly delegate* unmanaged<uint, void> _activeTexture;
    private readonly delegate* unmanaged<uint, uint, void> _attachShader;
    private readonly delegate* unmanaged<uint, uint, void> _bindBuffer;
    private readonly delegate* unmanaged<uint, uint, void> _bindFramebuffer;
    private readonly delegate* unmanaged<uint, uint, void> _bindTexture;
    private readonly delegate* unmanaged<uint, void> _bindVertexArray;
    private readonly delegate* unmanaged<uint, void> _blendEquation;
    private readonly delegate* unmanaged<uint, uint, void> _blendFunc;
    private readonly delegate* unmanaged<int, int, int, int, int, int, int, int, uint, uint, void> _blitFramebuffer;
    private readonly delegate* unmanaged<uint, nint, void*, uint, void> _bufferData;
    private readonly delegate* unmanaged<uint, void> _clear;
    private readonly delegate* unmanaged<float, float, float, float, void> _clearColor;
    private readonly delegate* unmanaged<nint, uint, ulong, uint> _clientWaitSync;
    private readonly delegate* unmanaged<uint, void> _compileShader;
    private readonly delegate* unmanaged<uint, int, int, int, int, int, int, int, void> _copyTexSubImage2D;
    private readonly delegate* unmanaged<uint> _createProgram;
    private readonly delegate* unmanaged<uint, uint> _createShader;
    private readonly delegate* unmanaged<int, uint*, void> _deleteBuffers;
    private readonly delegate* unmanaged<int, uint*, void> _deleteFramebuffers;
    private readonly delegate* unmanaged<nint, void> _deleteSync;
    private readonly delegate* unmanaged<int, uint*, void> _deleteTextures;
    private readonly delegate* unmanaged<uint, void> _disable;
    private readonly delegate* unmanaged<uint, int, int, void> _drawArrays;
    private readonly delegate* unmanaged<uint, int, int, int, void> _drawArraysInstanced;
    private readonly delegate* unmanaged<uint, void> _enable;
    private readonly delegate* unmanaged<uint, void> _enableVertexAttribArray;
    private readonly delegate* unmanaged<uint, uint, nint> _fenceSync;
    private readonly delegate* unmanaged<void> _finish;
    private readonly delegate* unmanaged<void> _flush;
    private readonly delegate* unmanaged<uint, uint, uint, uint, int, void> _framebufferTexture2D;
    private readonly delegate* unmanaged<int, uint*, void> _genBuffers;
    private readonly delegate* unmanaged<int, uint*, void> _genFramebuffers;
    private readonly delegate* unmanaged<int, uint*, void> _genTextures;
    private readonly delegate* unmanaged<int, uint*, void> _genVertexArrays;
    private readonly delegate* unmanaged<uint, void> _generateMipmap;
    private readonly delegate* unmanaged<uint> _getError;
    private readonly delegate* unmanaged<uint, int*, void> _getIntegerv;
    private readonly delegate* unmanaged<uint, int, int*, byte*, void> _getProgramInfoLog;
    private readonly delegate* unmanaged<uint, uint, int*, void> _getProgramiv;
    private readonly delegate* unmanaged<uint, int, int*, byte*, void> _getShaderInfoLog;
    private readonly delegate* unmanaged<uint, uint, int*, void> _getShaderiv;
    private readonly delegate* unmanaged<uint, byte*> _getString;
    private readonly delegate* unmanaged<uint, byte*, int> _getUniformLocation;
    private readonly delegate* unmanaged<uint, void> _linkProgram;
    private readonly delegate* unmanaged<uint, nint, nint, uint, void*> _mapBufferRange;
    private readonly delegate* unmanaged<uint, int, void> _pixelStorei;
    private readonly delegate* unmanaged<int, int, int, int, uint, uint, void*, void> _readPixels;
    private readonly delegate* unmanaged<int, int, int, int, void> _scissor;
    private readonly delegate* unmanaged<uint, int, byte**, int*, void> _shaderSource;
    private readonly delegate* unmanaged<uint, int, int, int, int, int, uint, uint, void*, void> _texImage2D;
    private readonly delegate* unmanaged<uint, int, int, int, int, int, int, uint, uint, void*, void> _texImage3D;
    private readonly delegate* unmanaged<uint, uint, int, void> _texParameteri;
    private readonly delegate* unmanaged<uint, int, int, int, int, int, uint, uint, void*, void> _texSubImage2D;
    private readonly delegate* unmanaged<int, float, void> _uniform1f;
    private readonly delegate* unmanaged<int, int, void> _uniform1i;
    private readonly delegate* unmanaged<int, float, float, void> _uniform2f;
    private readonly delegate* unmanaged<int, int, int, void> _uniform2i;
    private readonly delegate* unmanaged<int, float, float, float, void> _uniform3f;
    private readonly delegate* unmanaged<int, float, float, float, float, void> _uniform4f;
    private readonly delegate* unmanaged<int, int, byte, float*, void> _uniformMatrix3fv;
    private readonly delegate* unmanaged<uint, byte> _unmapBuffer;
    private readonly delegate* unmanaged<uint, void> _useProgram;
    private readonly delegate* unmanaged<uint, uint, void> _vertexAttribDivisor;
    private readonly delegate* unmanaged<uint, int, uint, byte, int, nint, void> _vertexAttribPointer;
    private readonly delegate* unmanaged<int, int, int, int, void> _viewport;
    private readonly delegate* unmanaged<uint, int, uint, int, int, void> _texStorage2D;

    /// <param name="find">Gives the address of a function, or zero.</param>
    public Gl(Func<string, nint> find)
    {
        nint Need(string name) => find(name) is var at && at != 0 ? at : throw new InvalidOperationException("The graphics card has no " + name);
        _activeTexture = (delegate* unmanaged<uint, void>)Need("glActiveTexture");
        _attachShader = (delegate* unmanaged<uint, uint, void>)Need("glAttachShader");
        _bindBuffer = (delegate* unmanaged<uint, uint, void>)Need("glBindBuffer");
        _bindFramebuffer = (delegate* unmanaged<uint, uint, void>)Need("glBindFramebuffer");
        _bindTexture = (delegate* unmanaged<uint, uint, void>)Need("glBindTexture");
        _bindVertexArray = (delegate* unmanaged<uint, void>)Need("glBindVertexArray");
        _blendEquation = (delegate* unmanaged<uint, void>)Need("glBlendEquation");
        _blendFunc = (delegate* unmanaged<uint, uint, void>)Need("glBlendFunc");
        _blitFramebuffer = (delegate* unmanaged<int, int, int, int, int, int, int, int, uint, uint, void>)Need("glBlitFramebuffer");
        _bufferData = (delegate* unmanaged<uint, nint, void*, uint, void>)Need("glBufferData");
        _clear = (delegate* unmanaged<uint, void>)Need("glClear");
        _clearColor = (delegate* unmanaged<float, float, float, float, void>)Need("glClearColor");
        _clientWaitSync = (delegate* unmanaged<nint, uint, ulong, uint>)Need("glClientWaitSync");
        _compileShader = (delegate* unmanaged<uint, void>)Need("glCompileShader");
        _copyTexSubImage2D = (delegate* unmanaged<uint, int, int, int, int, int, int, int, void>)Need("glCopyTexSubImage2D");
        _createProgram = (delegate* unmanaged<uint>)Need("glCreateProgram");
        _createShader = (delegate* unmanaged<uint, uint>)Need("glCreateShader");
        _deleteBuffers = (delegate* unmanaged<int, uint*, void>)Need("glDeleteBuffers");
        _deleteFramebuffers = (delegate* unmanaged<int, uint*, void>)Need("glDeleteFramebuffers");
        _deleteSync = (delegate* unmanaged<nint, void>)Need("glDeleteSync");
        _deleteTextures = (delegate* unmanaged<int, uint*, void>)Need("glDeleteTextures");
        _disable = (delegate* unmanaged<uint, void>)Need("glDisable");
        _drawArrays = (delegate* unmanaged<uint, int, int, void>)Need("glDrawArrays");
        _drawArraysInstanced = (delegate* unmanaged<uint, int, int, int, void>)Need("glDrawArraysInstanced");
        _enable = (delegate* unmanaged<uint, void>)Need("glEnable");
        _enableVertexAttribArray = (delegate* unmanaged<uint, void>)Need("glEnableVertexAttribArray");
        _fenceSync = (delegate* unmanaged<uint, uint, nint>)Need("glFenceSync");
        _finish = (delegate* unmanaged<void>)Need("glFinish");
        _flush = (delegate* unmanaged<void>)Need("glFlush");
        _framebufferTexture2D = (delegate* unmanaged<uint, uint, uint, uint, int, void>)Need("glFramebufferTexture2D");
        _genBuffers = (delegate* unmanaged<int, uint*, void>)Need("glGenBuffers");
        _genFramebuffers = (delegate* unmanaged<int, uint*, void>)Need("glGenFramebuffers");
        _genTextures = (delegate* unmanaged<int, uint*, void>)Need("glGenTextures");
        _genVertexArrays = (delegate* unmanaged<int, uint*, void>)Need("glGenVertexArrays");
        _generateMipmap = (delegate* unmanaged<uint, void>)Need("glGenerateMipmap");
        _getError = (delegate* unmanaged<uint>)Need("glGetError");
        _getIntegerv = (delegate* unmanaged<uint, int*, void>)Need("glGetIntegerv");
        _getProgramInfoLog = (delegate* unmanaged<uint, int, int*, byte*, void>)Need("glGetProgramInfoLog");
        _getProgramiv = (delegate* unmanaged<uint, uint, int*, void>)Need("glGetProgramiv");
        _getShaderInfoLog = (delegate* unmanaged<uint, int, int*, byte*, void>)Need("glGetShaderInfoLog");
        _getShaderiv = (delegate* unmanaged<uint, uint, int*, void>)Need("glGetShaderiv");
        _getString = (delegate* unmanaged<uint, byte*>)Need("glGetString");
        _getUniformLocation = (delegate* unmanaged<uint, byte*, int>)Need("glGetUniformLocation");
        _linkProgram = (delegate* unmanaged<uint, void>)Need("glLinkProgram");
        _mapBufferRange = (delegate* unmanaged<uint, nint, nint, uint, void*>)Need("glMapBufferRange");
        _pixelStorei = (delegate* unmanaged<uint, int, void>)Need("glPixelStorei");
        _readPixels = (delegate* unmanaged<int, int, int, int, uint, uint, void*, void>)Need("glReadPixels");
        _scissor = (delegate* unmanaged<int, int, int, int, void>)Need("glScissor");
        _shaderSource = (delegate* unmanaged<uint, int, byte**, int*, void>)Need("glShaderSource");
        _texImage2D = (delegate* unmanaged<uint, int, int, int, int, int, uint, uint, void*, void>)Need("glTexImage2D");
        _texImage3D = (delegate* unmanaged<uint, int, int, int, int, int, int, uint, uint, void*, void>)Need("glTexImage3D");
        _texParameteri = (delegate* unmanaged<uint, uint, int, void>)Need("glTexParameteri");
        _texSubImage2D = (delegate* unmanaged<uint, int, int, int, int, int, uint, uint, void*, void>)Need("glTexSubImage2D");
        _uniform1f = (delegate* unmanaged<int, float, void>)Need("glUniform1f");
        _uniform1i = (delegate* unmanaged<int, int, void>)Need("glUniform1i");
        _uniform2f = (delegate* unmanaged<int, float, float, void>)Need("glUniform2f");
        _uniform2i = (delegate* unmanaged<int, int, int, void>)Need("glUniform2i");
        _uniform3f = (delegate* unmanaged<int, float, float, float, void>)Need("glUniform3f");
        _uniform4f = (delegate* unmanaged<int, float, float, float, float, void>)Need("glUniform4f");
        _uniformMatrix3fv = (delegate* unmanaged<int, int, byte, float*, void>)Need("glUniformMatrix3fv");
        _unmapBuffer = (delegate* unmanaged<uint, byte>)Need("glUnmapBuffer");
        _useProgram = (delegate* unmanaged<uint, void>)Need("glUseProgram");
        _vertexAttribDivisor = (delegate* unmanaged<uint, uint, void>)Need("glVertexAttribDivisor");
        _vertexAttribPointer = (delegate* unmanaged<uint, int, uint, byte, int, nint, void>)Need("glVertexAttribPointer");
        _viewport = (delegate* unmanaged<int, int, int, int, void>)Need("glViewport");
        _texStorage2D = (delegate* unmanaged<uint, int, uint, int, int, void>)find("glTexStorage2D");
        Version = Marshal.PtrToStringUTF8((nint)GetString(0x1F02)) ?? "";
        Card = Marshal.PtrToStringUTF8((nint)GetString(0x1F01)) ?? "";
        IsEs = Version.Contains("ES", StringComparison.Ordinal);
    }

    public string Version { get; }
    public string Card { get; }
    public bool IsEs { get; }

    /// <summary>A Mac has no glTexStorage2D: there every level is made by itself.</summary>
    public bool HasStorage => _texStorage2D is not null;
    public void TexStorage2D(uint target, int levels, uint inner, int w, int h) => _texStorage2D(target, levels, inner, w, h);

    public void ActiveTexture(uint unit) => _activeTexture(unit);
    public void AttachShader(uint program, uint shader) => _attachShader(program, shader);
    public void BindBuffer(uint target, uint buffer) => _bindBuffer(target, buffer);
    public void BindFramebuffer(uint target, uint frame) => _bindFramebuffer(target, frame);
    public void BindTexture(uint target, uint texture) => _bindTexture(target, texture);
    public void BindVertexArray(uint array) => _bindVertexArray(array);
    public void BlendEquation(uint mode) => _blendEquation(mode);
    public void BlendFunc(uint source, uint target) => _blendFunc(source, target);
    public void BlitFramebuffer(int x0, int y0, int x1, int y1, int tx0, int ty0, int tx1, int ty1, uint mask, uint filter) => _blitFramebuffer(x0, y0, x1, y1, tx0, ty0, tx1, ty1, mask, filter);
    public void BufferData(uint target, nint size, void* data, uint usage) => _bufferData(target, size, data, usage);
    public void Clear(uint mask) => _clear(mask);
    public void ClearColor(float r, float g, float b, float a) => _clearColor(r, g, b, a);
    public uint ClientWaitSync(nint sync, uint flags, ulong timeout) => _clientWaitSync(sync, flags, timeout);
    public void CompileShader(uint shader) => _compileShader(shader);
    public void CopyTexSubImage2D(uint target, int level, int x, int y, int fromX, int fromY, int w, int h) => _copyTexSubImage2D(target, level, x, y, fromX, fromY, w, h);
    public uint CreateProgram() => _createProgram();
    public uint CreateShader(uint type) => _createShader(type);
    public void DeleteBuffers(int n, uint* ids) => _deleteBuffers(n, ids);
    public void DeleteFramebuffers(int n, uint* ids) => _deleteFramebuffers(n, ids);
    public void DeleteSync(nint sync) => _deleteSync(sync);
    public void DeleteTextures(int n, uint* ids) => _deleteTextures(n, ids);
    public void Disable(uint what) => _disable(what);
    public void DrawArrays(uint mode, int first, int count) => _drawArrays(mode, first, count);
    public void DrawArraysInstanced(uint mode, int first, int count, int instances) => _drawArraysInstanced(mode, first, count, instances);
    public void Enable(uint what) => _enable(what);
    public void EnableVertexAttribArray(uint index) => _enableVertexAttribArray(index);
    public nint FenceSync(uint condition, uint flags) => _fenceSync(condition, flags);
    public void Finish() => _finish();
    public void Flush() => _flush();
    public void FramebufferTexture2D(uint target, uint attachment, uint textureTarget, uint texture, int level) => _framebufferTexture2D(target, attachment, textureTarget, texture, level);
    public void GenBuffers(int n, uint* ids) => _genBuffers(n, ids);
    public void GenFramebuffers(int n, uint* ids) => _genFramebuffers(n, ids);
    public void GenTextures(int n, uint* ids) => _genTextures(n, ids);
    public void GenVertexArrays(int n, uint* ids) => _genVertexArrays(n, ids);
    public void GenerateMipmap(uint target) => _generateMipmap(target);
    public uint GetError() => _getError();
    public void GetIntegerv(uint name, int* value) => _getIntegerv(name, value);
    public void GetProgramInfoLog(uint program, int size, int* length, byte* text) => _getProgramInfoLog(program, size, length, text);
    public void GetProgramiv(uint program, uint name, int* value) => _getProgramiv(program, name, value);
    public void GetShaderInfoLog(uint shader, int size, int* length, byte* text) => _getShaderInfoLog(shader, size, length, text);
    public void GetShaderiv(uint shader, uint name, int* value) => _getShaderiv(shader, name, value);
    public byte* GetString(uint name) => _getString(name);
    public int GetUniformLocation(uint program, byte* name) => _getUniformLocation(program, name);
    public void LinkProgram(uint program) => _linkProgram(program);
    public void* MapBufferRange(uint target, nint offset, nint length, uint access) => _mapBufferRange(target, offset, length, access);
    public void PixelStorei(uint name, int value) => _pixelStorei(name, value);
    public void ReadPixels(int x, int y, int w, int h, uint format, uint type, void* data) => _readPixels(x, y, w, h, format, type, data);
    public void Scissor(int x, int y, int w, int h) => _scissor(x, y, w, h);
    public void ShaderSource(uint shader, int count, byte** text, int* length) => _shaderSource(shader, count, text, length);
    public void TexImage2D(uint target, int level, int inner, int w, int h, int border, uint format, uint type, void* data) => _texImage2D(target, level, inner, w, h, border, format, type, data);
    public void TexImage3D(uint target, int level, int inner, int w, int h, int d, int border, uint format, uint type, void* data) => _texImage3D(target, level, inner, w, h, d, border, format, type, data);
    public void TexParameteri(uint target, uint name, int value) => _texParameteri(target, name, value);
    public void TexSubImage2D(uint target, int level, int x, int y, int w, int h, uint format, uint type, void* data) => _texSubImage2D(target, level, x, y, w, h, format, type, data);
    public void Uniform1f(int at, float v) => _uniform1f(at, v);
    public void Uniform1i(int at, int v) => _uniform1i(at, v);
    public void Uniform2f(int at, float x, float y) => _uniform2f(at, x, y);
    public void Uniform2i(int at, int x, int y) => _uniform2i(at, x, y);
    public void Uniform3f(int at, float x, float y, float z) => _uniform3f(at, x, y, z);
    public void Uniform4f(int at, float x, float y, float z, float w) => _uniform4f(at, x, y, z, w);
    public void UniformMatrix3fv(int at, int count, byte transpose, float* v) => _uniformMatrix3fv(at, count, transpose, v);
    public byte UnmapBuffer(uint target) => _unmapBuffer(target);
    public void UseProgram(uint program) => _useProgram(program);
    public void VertexAttribDivisor(uint index, uint divisor) => _vertexAttribDivisor(index, divisor);
    public void VertexAttribPointer(uint index, int size, uint type, byte normalized, int stride, nint offset) => _vertexAttribPointer(index, size, type, normalized, stride, offset);
    public void Viewport(int x, int y, int w, int h) => _viewport(x, y, w, h);

    public uint Texture() { uint id; _genTextures(1, &id); return id; }
    public uint Frame() { uint id; _genFramebuffers(1, &id); return id; }
    public uint Buffer() { uint id; _genBuffers(1, &id); return id; }
    public uint Array() { uint id; _genVertexArrays(1, &id); return id; }
    public void DropTexture(uint id) => _deleteTextures(1, &id);
    public void DropFrame(uint id) => _deleteFramebuffers(1, &id);
    public void DropBuffer(uint id) => _deleteBuffers(1, &id);

    public int Uniform(uint program, string name)
    {
        fixed (byte* text = Encoding.UTF8.GetBytes(name + "\0")) return _getUniformLocation(program, text);
    }

    public uint Program(string vertex, string fragment)
    {
        var program = _createProgram();
        foreach (var (kind, source) in new[] { (0x8B31u, vertex), (0x8B30u, fragment) })
        {
            var shader = _createShader(kind);
            fixed (byte* text = Encoding.UTF8.GetBytes(source + "\0")) { var one = text; _shaderSource(shader, 1, &one, null); }
            _compileShader(shader);
            int isGood;
            _getShaderiv(shader, 0x8B81, &isGood);
            if (isGood == 0) throw new InvalidOperationException(Log(shader, isShader: true));
            _attachShader(program, shader);
        }
        _linkProgram(program);
        int isLinked;
        _getProgramiv(program, 0x8B82, &isLinked);
        if (isLinked == 0) throw new InvalidOperationException(Log(program, isShader: false));
        return program;
    }

    private string Log(uint id, bool isShader)
    {
        var text = stackalloc byte[4000];
        int length;
        if (isShader) _getShaderInfoLog(id, 4000, &length, text);
        else _getProgramInfoLog(id, 4000, &length, text);
        return Encoding.UTF8.GetString(text, length);
    }
}
