using System.Reflection;
using System.Runtime.InteropServices;
using GuiTech;
using Xunit;

namespace GuiTech.Tests;

public sealed class RamOptimizerMetricsTests
{
    private const ulong GiB = RamMetricsCalculator.BytesPerGiB;

    [Fact]
    public void Coleta_completa_converte_unidades_e_calcula_uso_commit_e_percentual()
    {
        var native = new FakeNativeMemory
        {
            InstalledKib = 8UL * GiB / 1024UL,
            Physical = new RamNativePhysicalMemory(8UL * GiB, 2UL * GiB),
            Performance = new RamNativePerformance(512, 1024, 4096, 123),
        };
        var fallback = new FakeInstalledFallback();
        var source = new WindowsRamMemorySource(native, fallback, new RamOptimizerTestClock());

        var result = source.Read();

        Assert.Equal(8UL * GiB, result.InstalledBytes);
        Assert.Equal("GetPhysicallyInstalledSystemMemory", result.InstalledSource);
        Assert.Equal(8UL * GiB, result.UsableBytes);
        Assert.Equal(2UL * GiB, result.AvailableBytes);
        Assert.Equal(6UL * GiB, result.InUseBytes);
        Assert.Equal(75.0, result.UtilizationPercent!.Value, 6);
        Assert.Equal(2UL * 1024UL * 1024UL, result.CommittedBytes);
        Assert.Equal(4UL * 1024UL * 1024UL, result.CommitLimitBytes);
        Assert.Equal(123U, result.ProcessCount);
        Assert.Equal(0, fallback.Calls);
    }

    [Fact]
    public void Falha_da_api_de_instalada_usa_fallback_wmi()
    {
        var native = new FakeNativeMemory();
        var fallback = new FakeInstalledFallback { Bytes = 16UL * GiB };
        var source = new WindowsRamMemorySource(native, fallback, new RamOptimizerTestClock());

        var result = source.Read();

        Assert.Equal(16UL * GiB, result.InstalledBytes);
        Assert.Equal("WMI Win32_PhysicalMemory", result.InstalledSource);
        Assert.Equal(1, fallback.Calls);
    }

    [Fact]
    public void Falha_das_duas_fontes_deixa_instalada_indisponivel_sem_apagar_demais_metricas()
    {
        var native = new FakeNativeMemory
        {
            Physical = new RamNativePhysicalMemory(8UL * GiB, 3UL * GiB),
        };
        var fallback = new FakeInstalledFallback { Bytes = null };
        var source = new WindowsRamMemorySource(native, fallback, new RamOptimizerTestClock());

        var result = source.Read();

        Assert.Null(result.InstalledBytes);
        Assert.Null(result.InstalledSource);
        Assert.Equal(8UL * GiB, result.UsableBytes);
        Assert.Equal(3UL * GiB, result.AvailableBytes);
    }

    [Fact]
    public void Zero_ou_overflow_na_api_de_instalada_aciona_fallback()
    {
        var zero = new WindowsRamMemorySource(
            new FakeNativeMemory { InstalledKib = 0 },
            new FakeInstalledFallback { Bytes = 4UL * GiB },
            new RamOptimizerTestClock()).Read();
        var overflow = new WindowsRamMemorySource(
            new FakeNativeMemory { InstalledKib = ulong.MaxValue },
            new FakeInstalledFallback { Bytes = 4UL * GiB },
            new RamOptimizerTestClock()).Read();

        Assert.Equal(4UL * GiB, zero.InstalledBytes);
        Assert.Equal(4UL * GiB, overflow.InstalledBytes);
        Assert.Equal("WMI Win32_PhysicalMemory", overflow.InstalledSource);
    }

    [Fact]
    public void Excecao_na_api_principal_tambem_usa_fallback()
    {
        var native = new FakeNativeMemory { ThrowOnInstalled = true };
        var fallback = new FakeInstalledFallback { Bytes = 8UL * GiB };
        var result = new WindowsRamMemorySource(native, fallback, new RamOptimizerTestClock()).Read();

        Assert.Equal(8UL * GiB, result.InstalledBytes);
        Assert.Equal(1, fallback.Calls);
    }

    [Fact]
    public void Falha_na_memoria_fisica_gera_campos_nullable()
    {
        var result = new WindowsRamMemorySource(
            new FakeNativeMemory(), new FakeInstalledFallback(), new RamOptimizerTestClock()).Read();

        Assert.Null(result.UsableBytes);
        Assert.Null(result.AvailableBytes);
        Assert.Null(result.InUseBytes);
        Assert.Null(result.UtilizationPercent);
    }

    [Fact]
    public void Disponivel_maior_que_utilizavel_e_inconsistente_e_nao_produz_numero_negativo()
    {
        var native = new FakeNativeMemory
        {
            Physical = new RamNativePhysicalMemory(4UL * GiB, 5UL * GiB),
        };
        var result = new WindowsRamMemorySource(native, new FakeInstalledFallback(), new RamOptimizerTestClock()).Read();

        Assert.Equal(4UL * GiB, result.UsableBytes);
        Assert.Null(result.AvailableBytes);
        Assert.Null(result.InUseBytes);
        Assert.Null(result.UtilizationPercent);
    }

    [Fact]
    public void Disponivel_zero_e_valido_e_resulta_em_cem_porcento()
    {
        var native = new FakeNativeMemory { Physical = new RamNativePhysicalMemory(4UL * GiB, 0) };
        var result = new WindowsRamMemorySource(native, new FakeInstalledFallback(), new RamOptimizerTestClock()).Read();

        Assert.Equal(0UL, result.AvailableBytes);
        Assert.Equal(4UL * GiB, result.InUseBytes);
        Assert.Equal(100.0, result.UtilizationPercent!.Value, 6);
    }

    [Fact]
    public void Utilizavel_zero_nao_gera_divisao_por_zero_nem_disponivel_presumida()
    {
        var native = new FakeNativeMemory { Physical = new RamNativePhysicalMemory(0, 0) };
        var result = new WindowsRamMemorySource(native, new FakeInstalledFallback(), new RamOptimizerTestClock()).Read();

        Assert.Null(result.UsableBytes);
        Assert.Null(result.AvailableBytes);
        Assert.Null(result.UtilizationPercent);
    }

    [Fact]
    public void Overflow_no_commit_nao_apaga_limite_ou_quantidade_de_processos()
    {
        var native = new FakeNativeMemory
        {
            Performance = new RamNativePerformance(ulong.MaxValue, 2, 4096, 77),
        };
        var result = new WindowsRamMemorySource(native, new FakeInstalledFallback(), new RamOptimizerTestClock()).Read();

        Assert.Null(result.CommittedBytes);
        Assert.Equal(8192UL, result.CommitLimitBytes);
        Assert.Equal(77U, result.ProcessCount);
    }

    [Fact]
    public void Page_size_zero_invalida_commit_mas_preserva_process_count()
    {
        var native = new FakeNativeMemory { Performance = new RamNativePerformance(10, 20, 0, 42) };
        var result = new WindowsRamMemorySource(native, new FakeInstalledFallback(), new RamOptimizerTestClock()).Read();

        Assert.Null(result.CommittedBytes);
        Assert.Null(result.CommitLimitBytes);
        Assert.Equal(42U, result.ProcessCount);
    }

    [Fact]
    public void Falha_de_performance_deixa_commit_e_process_count_indisponiveis()
    {
        var result = new WindowsRamMemorySource(
            new FakeNativeMemory(), new FakeInstalledFallback(), new RamOptimizerTestClock()).Read();

        Assert.Null(result.CommittedBytes);
        Assert.Null(result.CommitLimitBytes);
        Assert.Null(result.ProcessCount);
    }

    [Fact]
    public void Calculo_de_paginas_detecta_overflow_e_page_size_invalido()
    {
        Assert.Null(RamMetricsCalculator.PagesToBytes(ulong.MaxValue, 4096));
        Assert.Null(RamMetricsCalculator.PagesToBytes(1, 0));
        Assert.Equal(0UL, RamMetricsCalculator.PagesToBytes(0, 4096));
    }

    [Fact]
    public void Conversoes_usam_unidades_binarias_e_preservam_indisponibilidade()
    {
        Assert.Equal(1.0, RamMetricsCalculator.BytesToMiB(1024UL * 1024UL));
        Assert.Equal(1.5, RamMetricsCalculator.BytesToGiB(GiB + GiB / 2));
        Assert.Null(RamMetricsCalculator.BytesToMiB(null));
        Assert.Null(RamMetricsCalculator.BytesToGiB(null));
        Assert.Equal("Indisponível", RamMetricText.GiB(null));
        Assert.Equal("Indisponível", RamMetricText.MiB(null));
        Assert.Equal("Indisponível", RamMetricText.Percent(null));
    }

    [Fact]
    public void Estruturas_nativas_tem_layout_esperado_sem_chamar_o_windows()
    {
        var memoryType = typeof(WindowsNativeMemoryApi).GetNestedType("MemoryStatusExNative", BindingFlags.NonPublic)!;
        var performanceType = typeof(WindowsNativeMemoryApi).GetNestedType("PerformanceInformationNative", BindingFlags.NonPublic)!;

        Assert.Equal(64, Marshal.SizeOf(memoryType));
        Assert.Equal(Environment.Is64BitProcess ? 104 : 56, Marshal.SizeOf(performanceType));
    }

    private sealed class FakeNativeMemory : IRamNativeMemoryApi
    {
        public ulong? InstalledKib { get; init; }
        public RamNativePhysicalMemory? Physical { get; init; }
        public RamNativePerformance? Performance { get; init; }
        public bool ThrowOnInstalled { get; init; }

        public bool TryGetInstalledKib(out ulong installedKib)
        {
            if (ThrowOnInstalled) throw new InvalidOperationException("falha simulada");
            installedKib = InstalledKib ?? 0;
            return InstalledKib.HasValue;
        }

        public bool TryGetPhysicalMemory(out RamNativePhysicalMemory memory)
        {
            memory = Physical ?? default;
            return Physical.HasValue;
        }

        public bool TryGetPerformance(out RamNativePerformance performance)
        {
            performance = Performance ?? default;
            return Performance.HasValue;
        }
    }

    private sealed class FakeInstalledFallback : IRamInstalledMemoryFallback
    {
        public ulong? Bytes { get; init; }
        public int Calls { get; private set; }
        public ulong? TryReadInstalledBytes()
        {
            Calls++;
            return Bytes;
        }
    }
}

public sealed class RamOptimizerProcessTests
{
    [Fact]
    public void Inventario_ordena_por_working_set_e_preserva_pid_nome_e_caminho()
    {
        var a = new FakeProcess(10, "pequeno", 100, @"C:\Apps\pequeno.exe");
        var b = new FakeProcess(20, "maior", 300, null);
        var c = new FakeProcess(30, "medio", 200, @"C:\Apps\medio.exe");
        var inventory = new WindowsRamProcessInventory(new FakeProcessProvider(a, b, c));

        var result = inventory.ReadTop(2);

        Assert.Equal(new[] { 20, 30 }, result.Select(p => p.ProcessId).ToArray());
        Assert.Equal(300UL, result[0].WorkingSetBytes);
        Assert.Null(result[0].ExecutablePath);
        Assert.Equal(@"C:\Apps\medio.exe", result[1].ExecutablePath);
        Assert.All(new[] { a, b, c }, process => Assert.Equal(1, process.DisposeCount));
    }

    [Fact]
    public void Processo_encerrado_durante_coleta_nao_interrompe_os_demais()
    {
        var ended = new FakeProcess(10, "encerrou", 0, null) { ThrowOnWorkingSet = true };
        var valid = new FakeProcess(20, "valido", 200, null);
        var inventory = new WindowsRamProcessInventory(new FakeProcessProvider(ended, valid));

        var result = inventory.ReadTop(10);

        Assert.Equal(2, result.Count);
        Assert.Null(result.Single(p => p.ProcessId == 10).WorkingSetBytes);
        Assert.Equal(200UL, result.Single(p => p.ProcessId == 20).WorkingSetBytes);
        Assert.Equal(1, ended.DisposeCount);
        Assert.Equal(1, valid.DisposeCount);
    }

    [Fact]
    public void Acesso_negado_e_caminho_indisponivel_ficam_nullable()
    {
        var denied = new FakeProcess(10, "protegido", 0, null)
        {
            DenyWorkingSet = true,
            ThrowOnPath = true,
        };
        var inventory = new WindowsRamProcessInventory(new FakeProcessProvider(denied));

        var item = Assert.Single(inventory.ReadTop(10));

        Assert.Null(item.WorkingSetBytes);
        Assert.Null(item.ExecutablePath);
        Assert.Equal(1, denied.DisposeCount);
    }

    [Fact]
    public void Falha_individual_de_identidade_descarta_item_e_libera_todos_os_processos()
    {
        var invalid = new FakeProcess(10, "invalido", 100, null) { ThrowOnName = true };
        var valid = new FakeProcess(20, "valido", 200, null);
        var inventory = new WindowsRamProcessInventory(new FakeProcessProvider(invalid, valid));

        var item = Assert.Single(inventory.ReadTop(10));

        Assert.Equal(20, item.ProcessId);
        Assert.Equal(1, invalid.DisposeCount);
        Assert.Equal(1, valid.DisposeCount);
    }

    [Fact]
    public void Falha_geral_da_enumeracao_retorna_colecao_vazia_sem_excecao()
    {
        var inventory = new WindowsRamProcessInventory(new FakeProcessProvider { ThrowOnEnumerate = true });
        Assert.Empty(inventory.ReadTop(10));
    }

    [Fact]
    public void Limite_zero_nao_enumera_e_limite_negativo_e_recusado()
    {
        var provider = new FakeProcessProvider(new FakeProcess(1, "teste", 1, null));
        var inventory = new WindowsRamProcessInventory(provider);

        Assert.Empty(inventory.ReadTop(0));
        Assert.Equal(0, provider.Calls);
        Assert.Throws<ArgumentOutOfRangeException>(() => inventory.ReadTop(-1));
    }

    private sealed class FakeProcessProvider : IRamProcessProvider
    {
        private readonly IReadOnlyList<IRamProcessHandle> _processes;
        public FakeProcessProvider(params IRamProcessHandle[] processes) => _processes = processes;
        public bool ThrowOnEnumerate { get; init; }
        public int Calls { get; private set; }

        public IReadOnlyList<IRamProcessHandle> GetProcesses()
        {
            Calls++;
            if (ThrowOnEnumerate) throw new UnauthorizedAccessException("falha simulada");
            return _processes;
        }
    }

    private sealed class FakeProcess : IRamProcessHandle
    {
        private readonly long _workingSet;
        private readonly string? _path;
        private readonly string _name;
        public FakeProcess(int id, string name, long workingSet, string? path)
        {
            Id = id;
            _name = name;
            _workingSet = workingSet;
            _path = path;
        }

        public int Id { get; }
        public string ProcessName => ThrowOnName ? throw new InvalidOperationException("encerrou") : _name;
        public long WorkingSet64 => ThrowOnWorkingSet ? throw new InvalidOperationException("encerrou") :
            DenyWorkingSet ? throw new UnauthorizedAccessException("negado") : _workingSet;
        public string? ExecutablePath => ThrowOnPath ? throw new UnauthorizedAccessException("negado") : _path;
        public bool ThrowOnName { get; init; }
        public bool ThrowOnWorkingSet { get; init; }
        public bool DenyWorkingSet { get; init; }
        public bool ThrowOnPath { get; init; }
        public int DisposeCount { get; private set; }
        public void Dispose() => DisposeCount++;
    }
}
