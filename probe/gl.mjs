// Writes Core/Gl.cs: the calls of OpenGL ES 3.0 the canvas needs, as function pointers.
import { writeFileSync } from 'node:fs';
const calls = `
void ActiveTexture(uint unit)|void AttachShader(uint program, uint shader)|void BindBuffer(uint target, uint buffer)|void BindFramebuffer(uint target, uint frame)
void BindTexture(uint target, uint texture)|void BindVertexArray(uint array)|void BlendEquation(uint mode)|void BlendFunc(uint source, uint target)
void BlitFramebuffer(int x0, int y0, int x1, int y1, int tx0, int ty0, int tx1, int ty1, uint mask, uint filter)|void BufferData(uint target, nint size, void* data, uint usage)
void Clear(uint mask)|void ClearColor(float r, float g, float b, float a)|uint ClientWaitSync(nint sync, uint flags, ulong timeout)|void CompileShader(uint shader)
void CopyTexSubImage2D(uint target, int level, int x, int y, int fromX, int fromY, int w, int h)|uint CreateProgram()|uint CreateShader(uint type)|void DeleteBuffers(int n, uint* ids)
void DeleteFramebuffers(int n, uint* ids)|void DeleteSync(nint sync)|void DeleteTextures(int n, uint* ids)|void Disable(uint what)|void DrawArrays(uint mode, int first, int count)
void DrawArraysInstanced(uint mode, int first, int count, int instances)|void Enable(uint what)|void EnableVertexAttribArray(uint index)|nint FenceSync(uint condition, uint flags)|void Finish()|void Flush()
void FramebufferTexture2D(uint target, uint attachment, uint textureTarget, uint texture, int level)|void GenBuffers(int n, uint* ids)|void GenFramebuffers(int n, uint* ids)|void GenTextures(int n, uint* ids)
void GenVertexArrays(int n, uint* ids)|void GenerateMipmap(uint target)|uint GetError()|void GetIntegerv(uint name, int* value)|void GetProgramInfoLog(uint program, int size, int* length, byte* text)
void GetProgramiv(uint program, uint name, int* value)|void GetShaderInfoLog(uint shader, int size, int* length, byte* text)|void GetShaderiv(uint shader, uint name, int* value)|byte* GetString(uint name)
int GetUniformLocation(uint program, byte* name)|void LinkProgram(uint program)|void* MapBufferRange(uint target, nint offset, nint length, uint access)|void PixelStorei(uint name, int value)
void ReadPixels(int x, int y, int w, int h, uint format, uint type, void* data)|void Scissor(int x, int y, int w, int h)|void ShaderSource(uint shader, int count, byte** text, int* length)
void TexImage2D(uint target, int level, int inner, int w, int h, int border, uint format, uint type, void* data)|void TexImage3D(uint target, int level, int inner, int w, int h, int d, int border, uint format, uint type, void* data)
void TexParameteri(uint target, uint name, int value)|void TexSubImage2D(uint target, int level, int x, int y, int w, int h, uint format, uint type, void* data)|void Uniform1f(int at, float v)|void Uniform1i(int at, int v)
void Uniform2f(int at, float x, float y)|void Uniform2i(int at, int x, int y)|void Uniform3f(int at, float x, float y, float z)|void Uniform4f(int at, float x, float y, float z, float w)
void UniformMatrix3fv(int at, int count, byte transpose, float* v)|byte UnmapBuffer(uint target)|void UseProgram(uint program)|void VertexAttribDivisor(uint index, uint divisor)
void VertexAttribPointer(uint index, int size, uint type, byte normalized, int stride, nint offset)|void Viewport(int x, int y, int w, int h)`.trim().split(/[|\n]/).map((line) => {
  const [, back, name, list] = line.match(/^(\S+) (\w+)\((.*)\)$/), args = list ? list.split(', ').map((a) => a.split(' ')) : [];
  return { back, name, args };
});
const field = (n) => '_' + n[0].toLowerCase() + n.slice(1);
const type = (c) => `delegate* unmanaged<${[...c.args.map(([t]) => t), c.back].join(', ')}>`;
writeFileSync(new URL('NativeCanvas/Core/Gl.cs', import.meta.url), `// Written by probe/gl.mjs.
using System.Runtime.InteropServices;
using System.Text;

namespace NativeCanvas.Core;

/// <summary>The part of OpenGL (ES 3.0 on Windows, 4.1 on a Mac) the canvas needs.</summary>
public sealed unsafe class Gl
{
${calls.map((c) => `    private readonly ${type(c)} ${field(c.name)};`).join('\n')}
    private readonly delegate* unmanaged<uint, int, uint, int, int, void> _texStorage2D;

    /// <param name="find">Gives the address of a function, or zero.</param>
    public Gl(Func<string, nint> find)
    {
        nint Need(string name) => find(name) is var at && at != 0 ? at : throw new InvalidOperationException("The graphics card has no " + name);
${calls.map((c) => `        ${field(c.name)} = (${type(c)})Need("gl${c.name}");`).join('\n')}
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

${calls.map((c) => `    public ${c.back} ${c.name}(${c.args.map((a) => a.join(' ')).join(', ')}) => ${field(c.name)}(${c.args.map(([, n]) => n).join(', ')});`).join('\n')}

    public uint Texture() { uint id; _genTextures(1, &id); return id; }
    public uint Frame() { uint id; _genFramebuffers(1, &id); return id; }
    public uint Buffer() { uint id; _genBuffers(1, &id); return id; }
    public uint Array() { uint id; _genVertexArrays(1, &id); return id; }
    public void DropTexture(uint id) => _deleteTextures(1, &id);
    public void DropFrame(uint id) => _deleteFramebuffers(1, &id);
    public void DropBuffer(uint id) => _deleteBuffers(1, &id);

    public int Uniform(uint program, string name)
    {
        fixed (byte* text = Encoding.UTF8.GetBytes(name + "\\0")) return _getUniformLocation(program, text);
    }

    public uint Program(string vertex, string fragment)
    {
        var program = _createProgram();
        foreach (var (kind, source) in new[] { (0x8B31u, vertex), (0x8B30u, fragment) })
        {
            var shader = _createShader(kind);
            fixed (byte* text = Encoding.UTF8.GetBytes(source + "\\0")) { var one = text; _shaderSource(shader, 1, &one, null); }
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
`);
