namespace XmlAuditfile.Validation;

/// <summary>Sees every row as it is emitted, and the end of the document.</summary>
internal interface IRowObserver
{
    /// <summary>
    /// True to also see the rows that are not handed out: the header, company and master data that a later part of a split
    /// audit file of complete files repeats. Such an observer checks each part on its own.
    /// </summary>
    bool ChecksEachPart { get; }

    void OnRow(AuditfileRow row);

    void OnEnd();
}
